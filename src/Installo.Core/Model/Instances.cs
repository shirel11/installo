namespace Installo.Core.Model;

/// <summary>
/// One extra instance of the product (YAML <c>instances.list[]</c>). Windows Installer installs it side by side with the
/// default instance, as a separate product with its own ProductCode, UpgradeCode and component GUIDs.
/// </summary>
/// <param name="Id">Short name of the instance. Also the value of the instance property and the name of the embedded transform (<c>id.mst</c>).</param>
/// <param name="ProductName">Product name of this instance (Add or remove programs, Start menu folder). Null keeps the product name.</param>
/// <param name="InstallDir">Install directory template of this instance (same form as the top level <c>installDir</c>). Null keeps the top level one.</param>
public sealed record InstanceSpec(string Id, string? ProductName = null, string? InstallDir = null)
{
    /// <summary>Longest instance id: the transform storage name <c>id.mst</c> has to fit in the 31 characters of an OLE storage name.</summary>
    public const int MaxIdLength = 20;

    /// <summary>The name of the embedded transform, for example <c>Instance2.mst</c>.</summary>
    public string TransformName => Id + ".mst";
}

/// <summary>Multiple instances of one product on one machine (YAML <c>instances:</c>).</summary>
public sealed record InstancesSpec
{
    /// <summary>The public property the instance transform sets to the instance id, for example <c>INSTANCEID</c>. Empty when there are no instances.</summary>
    public string Property { get; init; } = "";

    /// <summary>The extra instances. The default instance (no transform) always exists as well.</summary>
    public IReadOnlyList<InstanceSpec> List { get; init; } = [];

    /// <summary>True when no instance is declared.</summary>
    public bool IsEmpty => List.Count == 0;
}
