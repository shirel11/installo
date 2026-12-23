namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes produced by the YAML parser (INS1xxx).</summary>
public static class ParseCodes
{
    /// <summary>The text is not valid YAML (syntax error, duplicate key).</summary>
    public const string YamlSyntax = "INS1001";
    /// <summary>A key is not part of the format.</summary>
    public const string UnknownKey = "INS1002";
    /// <summary>A condition (<c>when</c>, script <c>condition</c>, custom requirement) reads a property that nothing defines.</summary>
    public const string UnknownConditionProperty = "INS1174";
    /// <summary>A required field is missing or empty.</summary>
    public const string MissingField = "INS1003";
    /// <summary>A value has the wrong shape (for example a list where text is expected).</summary>
    public const string WrongType = "INS1004";
    /// <summary>A value is not one of the allowed enum names.</summary>
    public const string InvalidEnum = "INS1005";
    /// <summary>A value is not a valid GUID.</summary>
    public const string InvalidGuid = "INS1006";
    /// <summary>A feature reference names a feature that is not declared.</summary>
    public const string UnknownFeature = "INS1007";
    /// <summary>Two features share the same id.</summary>
    public const string DuplicateFeature = "INS1008";
    /// <summary>The product version is malformed or beyond MSI limits.</summary>
    public const string InvalidVersion = "INS1009";
    /// <summary>product.upgradeCode is missing (message contains a fresh GUID).</summary>
    public const string MissingUpgradeCode = "INS1010";
    /// <summary>schemaVersion is not supported.</summary>
    public const string UnsupportedSchema = "INS1011";
    /// <summary>A value is well-formed YAML but not acceptable (bad number, bad identifier).</summary>
    public const string InvalidValue = "INS1012";
    /// <summary>The project file is larger than the parser reads (5 MB).</summary>
    public const string FileTooLarge = "INS1387";
    /// <summary>The YAML is nested too deeply, or its aliases form a cycle or expand to too much.</summary>
    public const string TooComplex = "INS1388";
    /// <summary>Warning: the 4th version field is ignored by upgrades.</summary>
    public const string RevisionIgnored = "INS1013";

    /// <summary>signing.command does not contain the {file} placeholder.</summary>
    public const string SigningCommandPlaceholder = "INS1014";
    /// <summary>A literal secret was written where an environment variable name is required.</summary>
    public const string LiteralSecret = "INS1015";
    /// <summary>The config edit format is not given and cannot be inferred from the file extension.</summary>
    public const string ConfigFormatUnknown = "INS1016";
    /// <summary>A JSON pointer does not start with '/'.</summary>
    public const string InvalidJsonPointer = "INS1017";
    /// <summary>A firewall rule has no program, port, service, ICMP protocol or remote addresses.</summary>
    public const string FirewallNeedsTarget = "INS1018";
    /// <summary>A firewall port is not a number, a range or a comma list.</summary>
    public const string InvalidPort = "INS1019";
    /// <summary>A firewall rule sets a port with a protocol other than tcp or udp.</summary>
    public const string ProtocolAnyWithPort = "INS1020";
    /// <summary>Firewall profiles are not all or a comma list of domain, private, public.</summary>
    public const string InvalidProfiles = "INS1021";
    /// <summary>A permission entry does not have exactly one of path, registry or service.</summary>
    public const string PermissionTargetCount = "INS1022";
    /// <summary>A permission right is not allowed for the target kind.</summary>
    public const string InvalidPermissionRight = "INS1023";
    /// <summary>A URL reservation url is not an http:// or https:// prefix ending in '/'.</summary>
    public const string InvalidUrlReservation = "INS1024";
    /// <summary>Warning: ui.logo is ignored because ui.style is none.</summary>
    public const string UiLogoIgnored = "INS1025";
    /// <summary>Warning: outputs.winget is on without wingetInstallerUrl, the manifest gets a placeholder.</summary>
    public const string WingetUrlMissing = "INS1026";
    /// <summary>A permission entry has both 'grant' and 'sddl'.</summary>
    public const string PermissionGrantAndSddl = "INS1027";
    /// <summary>A raw permission SDDL string cannot be parsed.</summary>
    public const string InvalidSddl = "INS1028";

    /// <summary>A prerequisite id is not in the catalog.</summary>
    public const string UnknownPrerequisite = "INS1040";
    /// <summary>The same prerequisite is listed twice.</summary>
    public const string DuplicatePrerequisite = "INS1041";
    /// <summary>bundle.fileName is not a plain .exe file name.</summary>
    public const string InvalidBundleFileName = "INS1042";
    /// <summary>Warning: a bundle section exists but there are no prerequisites, so no setup.exe is produced.</summary>
    public const string BundleWithoutPrerequisites = "INS1043";

    /// <summary>A custom prerequisite (name, source, url, driver, arguments, codes) is malformed.</summary>
    public const string InvalidCustomPrerequisite = "INS1044";
    /// <summary>A custom prerequisite detection rule is malformed.</summary>
    public const string InvalidDetectRule = "INS1045";

    /// <summary>The bundle accent color is not a <c>#RRGGBB</c> value.</summary>
    public const string InvalidBundleAccent = "INS1046";
    /// <summary>A <c>bundle.chain</c> item is not valid (missing name or file, unknown type, bad condition or property).</summary>
    public const string InvalidChainPackage = "INS1270";
    /// <summary>Two <c>bundle.chain</c> items have the same id, or the chain names <c>product</c> twice.</summary>
    public const string DuplicateChainPackage = "INS1271";

    /// <summary>An <c>expect</c> entry does not have exactly one assertion kind (file, registry, service, run, http, port, shortcut, environment).</summary>
    public const string ExpectKindCount = "INS1100";
    /// <summary>An <c>expect[].after</c> entry is not install, upgrade or repair.</summary>
    public const string InvalidExpectPhase = "INS1101";
    /// <summary>A number in an <c>expect</c> entry is outside its allowed range (timeoutSeconds, status, port).</summary>
    public const string ExpectNumberOutOfRange = "INS1102";
    /// <summary>An <c>expect[].http</c> URL is not an http or https URL to localhost, 127.0.0.1 or [::1].</summary>
    public const string InvalidExpectUrl = "INS1103";
    /// <summary>An <c>expect[].registry</c> key does not start with HKLM, HKCU, HKCR or HKU and a key path.</summary>
    public const string InvalidExpectRegistry = "INS1104";
    /// <summary>An <c>expect[].minVersion</c> is not a version with two to four numeric fields.</summary>
    public const string InvalidExpectVersion = "INS1105";

    /// <summary>A <c>${name}</c> reference names a variable that is not declared (not in <c>variables</c>, the profile or <c>--var</c>).</summary>
    public const string UnknownVariable = "INS1130";
    /// <summary>The requested build profile is not declared under <c>profiles</c>.</summary>
    public const string UnknownProfile = "INS1131";
    /// <summary>A <c>${git.*}</c> variable is used but Git is not installed, the folder is not a repository, or there is no tag.</summary>
    public const string GitUnavailable = "INS1132";
    /// <summary>A <c>variables</c> or <c>profiles</c> section is malformed (bad name, reserved name, value that is not text).</summary>
    public const string InvalidVariableDefinition = "INS1133";
    /// <summary>Variables refer to each other in a circle.</summary>
    public const string CircularVariable = "INS1134";
    /// <summary>A <c>${</c> reference is not closed or has no name.</summary>
    public const string MalformedVariableReference = "INS1135";
    /// <summary>A <c>${env:NAME}</c> reference names an environment variable that is not set.</summary>
    public const string EnvironmentVariableNotSet = "INS1136";
    /// <summary>An ADMX policy name is not a valid id (letters, digits, underscore; no double underscore).</summary>
    public const string InvalidAdmxName = "INS1190";
    /// <summary>Two ADMX policies have the same name.</summary>
    public const string DuplicateAdmxName = "INS1191";
    /// <summary>An ADMX section has no policies, or an enum policy has no items, or items are given for another type.</summary>
    public const string InvalidAdmxShape = "INS1192";
    /// <summary>An ADMX registry location is not valid (hive, key or value name).</summary>
    public const string InvalidAdmxRegistry = "INS1193";
    /// <summary>An <c>outputs.msix.identityName</c> is not a valid package identity name.</summary>
    public const string InvalidMsixIdentity = "INS1194";
    /// <summary>An <c>outputs.msix.publisher</c> is not a distinguished name such as <c>CN=Acme</c>.</summary>
    public const string InvalidMsixPublisher = "INS1195";
    /// <summary>An <c>outputs.msix.capabilities</c> entry is not a valid capability name.</summary>
    public const string InvalidMsixCapability = "INS1196";
    /// <summary>An <c>outputs.msix.minVersion</c> is not a four-part Windows version.</summary>
    public const string InvalidMsixVersion = "INS1197";

    /// <summary><c>outputs.msix.appInstaller</c> has a URI that is not absolute https, http or file, or an update interval outside 0 to 255 hours.</summary>
    public const string InvalidAppInstaller = "INS1301";
    /// <summary><c>ui.accent</c> is not a <c>#RRGGBB</c> color.</summary>
    public const string InvalidUiAccent = "INS1118";
    /// <summary>A <c>services[].recovery</c> entry is not valid: a <c>run</c> action without <c>command</c>, a <c>command</c> without a <c>run</c> action, or a number out of range.</summary>
    public const string InvalidServiceRecovery = "INS1119";
    /// <summary>A firewall rule has <c>icmpTypes</c> without an ICMP protocol, or the list is not type:code pairs.</summary>
    public const string FirewallIcmpTypes = "INS1290";
    /// <summary>A firewall rule has <c>interfaceTypes</c> other than all or a list of lan, wireless, remoteAccess.</summary>
    public const string FirewallInterfaceTypes = "INS1291";
    /// <summary>A firewall rule sets <c>edgeTraversal</c> but is not an inbound allow rule.</summary>
    public const string FirewallEdgeTraversal = "INS1292";
    /// <summary>A config edit has <c>namespaces</c> on a JSON file, or a prefix or URI that is not valid.</summary>
    public const string ConfigNamespaces = "INS1293";
    /// <summary>
    /// A config edit's action does not fit its path or value: a JSON pointer ending in <c>-</c> outside a set edit, an XML ensure edit whose XPath
    /// is not a simple absolute path, or an XML add edit whose value is not one element.
    /// </summary>
    public const string ConfigEditAction = "INS1294";
}
