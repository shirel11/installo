namespace Installo.ManagedActions;

/// <summary>A Windows Installer call failed. <see cref="ErrorCode"/> is the Win32 error code.</summary>
public sealed class InstallerException(int errorCode, string message) : Exception(message)
{
    /// <summary>Gets the Win32 error code returned by Windows Installer.</summary>
    public int ErrorCode { get; } = errorCode;
}

/// <summary>
/// The install session a custom action runs in. Every call goes to the Windows Installer session of the native custom action that started this
/// process, so it behaves like the msi.dll function of the same name.
/// </summary>
/// <remarks>
/// A deferred, rollback or commit action can read only <see cref="CustomActionData"/> and a few fixed properties (ProductCode, UserSID and the like);
/// it cannot set properties. Pass values from the YAML with <c>data:</c>, for example <c>data: "DIR=[INSTALLDIR];SERVER=[DB_SERVER]"</c>, and read
/// them with <see cref="GetData"/>.
/// </remarks>
public sealed class Session
{
    private readonly Stream _pipe;
    private readonly object _lock = new();
    private readonly string _encodedData;

    internal Session(Stream pipe, string customActionData, int flags)
    {
        _pipe = pipe;
        // The native side encodes '%' everywhere, and ';' and '=' inside a property value (EncodePairs in pinned.cpp).
        _encodedData = customActionData;
        CustomActionData = Uri.UnescapeDataString(customActionData);
        IsDeferred = (flags & 1) != 0;
        IsRollback = (flags & 2) != 0;
        IsCommit = (flags & 4) != 0;
    }

    /// <summary>Gets the text given by <c>data:</c> in the YAML (empty for immediate actions).</summary>
    public string CustomActionData { get; }

    /// <summary>Gets a value indicating whether the action runs in the install script (deferred, rollback or commit).</summary>
    public bool IsDeferred { get; }

    /// <summary>Gets a value indicating whether the action runs because the install is rolling back.</summary>
    public bool IsRollback { get; }

    /// <summary>Gets a value indicating whether the action is a commit action.</summary>
    public bool IsCommit { get; }

    /// <summary>Gets or sets a property (MsiGetProperty, MsiSetProperty). Setting is for immediate actions only.</summary>
    public string this[string name]
    {
        get => Call(new PipeProtocol.Writer(PipeProtocol.GetProperty).Add(name)).String();
        set => Call(new PipeProtocol.Writer(PipeProtocol.SetProperty).Add(name).Add(value ?? ""));
    }

    /// <summary>
    /// Reads one value of <see cref="CustomActionData"/> written as <c>KEY=value</c> pairs separated by ';'. Only the ';' and '=' written in the YAML
    /// separate: the value of a property may contain both and stays one value. Splitting <see cref="CustomActionData"/> yourself does not have that protection.
    /// Returns null when the key is not present.
    /// </summary>
    public string? GetData(string key)
    {
        foreach (var pair in _encodedData.Split(';'))
        {
            var at = pair.IndexOf('=');
            if (at > 0 && string.Equals(Uri.UnescapeDataString(pair[..at]).Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(at + 1)..]);
            }
        }

        return null;
    }

    /// <summary>Writes a line to the install log (an INSTALLMESSAGE_INFO message).</summary>
    public void Log(string message) => Call(new PipeProtocol.Writer(PipeProtocol.Log).Add(message ?? ""));

    /// <summary>Sends a message to the installer (MsiProcessMessage). <paramref name="fields"/>[0] is field 0 (the template), and so on.</summary>
    /// <returns>The user's answer; <see cref="MessageResult.Cancel"/> means the user cancelled the install.</returns>
    public MessageResult Message(InstallMessage messageType, params string[] fields)
    {
        var writer = new PipeProtocol.Writer(PipeProtocol.Message).Add((int)messageType).Add(fields.Length);
        foreach (var field in fields)
        {
            writer.Add(field ?? "");
        }

        return (MessageResult)Call(writer).Int();
    }

    /// <summary>Reads a run mode (MsiGetMode).</summary>
    public bool GetMode(InstallRunMode mode) => Call(new PipeProtocol.Writer(PipeProtocol.GetMode).Add((int)mode)).Int() != 0;

    /// <summary>Sets a run mode (MsiSetMode); only <see cref="InstallRunMode.RebootAtEnd"/> and <see cref="InstallRunMode.RebootNow"/> can be set.</summary>
    public void SetMode(InstallRunMode mode, bool value) => Call(new PipeProtocol.Writer(PipeProtocol.SetMode).Add((int)mode).Add(value ? 1 : 0));

    /// <summary>Formats text with property references such as <c>[INSTALLDIR]</c> (MsiFormatRecord).</summary>
    public string Format(string text) => Call(new PipeProtocol.Writer(PipeProtocol.Format).Add(text ?? "")).String();

    /// <summary>Evaluates a condition (MsiEvaluateCondition). An empty condition is true; a malformed one throws.</summary>
    public bool EvaluateCondition(string condition)
    {
        var result = Call(new PipeProtocol.Writer(PipeProtocol.EvaluateCondition).Add(condition ?? "")).Int();
        return result switch
        {
            0 => false,
            1 or 2 => true,
            _ => throw new InstallerException(1627, $"The condition '{condition}' is not valid."),
        };
    }

    /// <summary>The full path of a directory (MsiGetTargetPath). Immediate actions only, after CostFinalize.</summary>
    public string GetTargetPath(string directory) => Call(new PipeProtocol.Writer(PipeProtocol.GetTargetPath).Add(directory)).String();

    /// <summary>Changes the path of a directory (MsiSetTargetPath). Immediate actions only, after CostFinalize.</summary>
    public void SetTargetPath(string directory, string path) => Call(new PipeProtocol.Writer(PipeProtocol.SetTargetPath).Add(directory).Add(path));

    /// <summary>The installed state and the requested action of a feature (MsiGetFeatureState). Immediate actions only.</summary>
    public (InstallState Installed, InstallState Action) GetFeatureState(string feature)
    {
        var reply = Call(new PipeProtocol.Writer(PipeProtocol.GetFeatureState).Add(feature));
        return ((InstallState)reply.Int(), (InstallState)reply.Int());
    }

    /// <summary>Requests an action for a feature (MsiSetFeatureState). Immediate actions only, after CostFinalize.</summary>
    public void SetFeatureState(string feature, InstallState state) => Call(new PipeProtocol.Writer(PipeProtocol.SetFeatureState).Add(feature).Add((int)state));

    /// <summary>The installed state and the requested action of a component (MsiGetComponentState). Immediate actions only.</summary>
    public (InstallState Installed, InstallState Action) GetComponentState(string component)
    {
        var reply = Call(new PipeProtocol.Writer(PipeProtocol.GetComponentState).Add(component));
        return ((InstallState)reply.Int(), (InstallState)reply.Int());
    }

    internal void Finish(int result)
    {
        lock (_lock)
        {
            new PipeProtocol.Writer(PipeProtocol.Done).Add(result).SendTo(_pipe);
        }
    }

    private PipeProtocol.Reader Call(PipeProtocol.Writer request)
    {
        lock (_lock)
        {
            request.SendTo(_pipe);
            var reply = PipeProtocol.Reader.ReceiveFrom(_pipe);
            if (reply.Op == PipeProtocol.Fail)
            {
                var code = reply.Int();
                throw new InstallerException(code, reply.String());
            }

            if (reply.Op != PipeProtocol.Ok)
            {
                throw new InvalidDataException($"Unexpected reply 0x{reply.Op:X2}.");
            }

            return reply;
        }
    }
}
