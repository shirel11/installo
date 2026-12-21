using System.IO.Pipes;
using System.Reflection;
using System.Runtime.Loader;

namespace Installo.ManagedActions;

/// <summary>
/// The host process. The native custom action starts <c>dotnet Installo.ManagedActions.dll &lt;pipe name&gt;</c> in the folder it unpacked, then serves
/// the session over that pipe. The host loads the user assembly from the same folder, calls the entry method and reports its result.
/// </summary>
internal static class Program
{
    private const int ExitBadArguments = 2;
    private const int ExitNoServer = 3;

    private static int Main(string[] args)
    {
        if (args.Length != 1 || !args[0].StartsWith("installo-ca-", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Installo.ManagedActions is started by Windows Installer to run .NET custom actions; it is not a program to run by hand.");
            return ExitBadArguments;
        }

        using var pipe = new NamedPipeClientStream(".", args[0], PipeDirection.InOut, PipeOptions.None);
        try
        {
            pipe.Connect(30_000);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            Console.Error.WriteLine($"Cannot connect to the installer: {ex.Message}");
            return ExitNoServer;
        }

        var start = PipeProtocol.Reader.ReceiveFrom(pipe);
        if (start.Op != PipeProtocol.Start)
        {
            return ExitNoServer;
        }

        var assemblyName = start.String();
        var entry = start.String();
        var session = new Session(pipe, start.String(), start.Int());
        session.Finish((int)Run(session, assemblyName, entry));
        return 0;
    }

    /// <summary>Loads the assembly, finds the entry and calls it. Every failure is logged through the session and becomes <see cref="ActionResult.Failure"/>.</summary>
    internal static ActionResult Run(Session session, string assemblyName, string entry)
    {
        MethodInfo method;
        try
        {
            method = FindEntry(Path.Combine(AppContext.BaseDirectory, assemblyName), entry);
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or TypeLoadException or MissingMethodException or ArgumentException)
        {
            session.Log($"Installo: cannot load the .NET custom action {entry} from {assemblyName}: {ex.Message}");
            return ActionResult.Failure;
        }

        try
        {
            var result = method.Invoke(null, [session]);
            return result is ActionResult actionResult ? actionResult : ActionResult.Success;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            session.Log($"Installo: the .NET custom action {entry} failed: {ex.InnerException}");
            return ActionResult.Failure;
        }
    }

    /// <summary>Finds <c>public static ActionResult Method(Session)</c> (or <c>void</c>) named by <paramref name="entry"/> (<c>Namespace.Type.Method</c>).</summary>
    internal static MethodInfo FindEntry(string assemblyPath, string entry)
    {
        var dot = entry.LastIndexOf('.');
        if (dot <= 0)
        {
            throw new ArgumentException($"'{entry}' is not Namespace.Type.Method.");
        }

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var type = assembly.GetType(entry[..dot], throwOnError: false)
            ?? throw new TypeLoadException($"The type {entry[..dot]} was not found in {Path.GetFileName(assemblyPath)}.");
        var method = type.GetMethod(entry[(dot + 1)..], BindingFlags.Public | BindingFlags.Static, [typeof(Session)]);
        if (method is null || (method.ReturnType != typeof(ActionResult) && method.ReturnType != typeof(void)))
        {
            throw new MissingMethodException($"{entry} must be 'public static ActionResult {entry[(dot + 1)..]}(Session session)'.");
        }

        return method;
    }
}
