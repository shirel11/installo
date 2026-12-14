namespace Installo.Core.Msi.Schema;

/// <summary>
/// Definitions of the standard Windows Installer database tables, in the column order the
/// Microsoft schema (and msi.dll) use. Use <see cref="All"/> to create every table.
/// </summary>
public static class MsiTables
{

    /// <summary>The <c>_Validation</c> table.</summary>
    public static readonly TableDefinition Validation = new("_Validation",
        Col("Table", ColumnType.Char, 32, ColumnCategory.Identifier, pk: true),
        Col("Column", ColumnType.Char, 32, ColumnCategory.Identifier, pk: true),
        Col("Nullable", ColumnType.Char, 4, null, set: "Y;N"),
        Col("MinValue", ColumnType.Long, 0, null, nullable: true, min: -2147483647, max: 2147483647),
        Col("MaxValue", ColumnType.Long, 0, null, nullable: true, min: -2147483647, max: 2147483647),
        Col("KeyTable", ColumnType.Char, 255, ColumnCategory.Identifier, nullable: true),
        Col("KeyColumn", ColumnType.Short, 0, null, nullable: true, min: 1, max: 32),
        Col("Category", ColumnType.Char, 32, null, nullable: true, set: "Text;Formatted;Template;Condition;Guid;Path;Version;Language;Identifier;Binary;UpperCase;LowerCase;Filename;Paths;AnyPath;WildCardFilename;RegPath;CustomSource;Property;Cabinet;Shortcut;FormattedSDDLText;Integer;DoubleInteger;TimeDate;DefaultDir"),
        Col("Set", ColumnType.Char, 255, ColumnCategory.Text, nullable: true),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Text, nullable: true));

    /// <summary>The <c>Property</c> table.</summary>
    public static readonly TableDefinition Property = new("Property",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Value", ColumnType.LongChar, 0, ColumnCategory.Text, localizable: true));

    /// <summary>The <c>Directory</c> table.</summary>
    public static readonly TableDefinition Directory = new("Directory",
        Col("Directory", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Directory_Parent", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Directory", keyColumn: 1),
        Col("DefaultDir", ColumnType.Char, 255, ColumnCategory.DefaultDir, localizable: true));

    /// <summary>The <c>Feature</c> table.</summary>
    public static readonly TableDefinition Feature = new("Feature",
        Col("Feature", ColumnType.Char, 38, ColumnCategory.Identifier, pk: true),
        Col("Feature_Parent", ColumnType.Char, 38, ColumnCategory.Identifier, nullable: true, keyTable: "Feature", keyColumn: 1),
        Col("Title", ColumnType.Char, 64, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Display", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("Level", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Directory_", ColumnType.Char, 72, ColumnCategory.UpperCase, nullable: true, keyTable: "Directory", keyColumn: 1),
        Col("Attributes", ColumnType.Short, 0, null, set: "0;1;2;4;5;6;8;9;10;16;17;18;20;21;22;24;25;26;32;33;34;36;37;38;48;49;50;52;53;54"));

    /// <summary>The <c>FeatureComponents</c> table.</summary>
    public static readonly TableDefinition FeatureComponents = new("FeatureComponents",
        Col("Feature_", ColumnType.Char, 38, ColumnCategory.Identifier, pk: true, keyTable: "Feature", keyColumn: 1),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>Component</c> table.</summary>
    public static readonly TableDefinition Component = new("Component",
        Col("Component", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("ComponentId", ColumnType.Char, 38, ColumnCategory.Guid, nullable: true),
        Col("Directory_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Directory", keyColumn: 1),
        Col("Attributes", ColumnType.Short, 0, null),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("KeyPath", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "File;Registry;ODBCDataSource", keyColumn: 1));

    /// <summary>The <c>File</c> table.</summary>
    public static readonly TableDefinition File = new("File",
        Col("File", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Filename, localizable: true),
        Col("FileSize", ColumnType.Long, 0, null, min: 0, max: 2147483647),
        Col("Version", ColumnType.Char, 72, ColumnCategory.Version, nullable: true, keyTable: "File", keyColumn: 1),
        Col("Language", ColumnType.Char, 20, ColumnCategory.Language, nullable: true),
        Col("Attributes", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("Sequence", ColumnType.Long, 0, null, min: 1, max: 2147483647));

    /// <summary>The <c>MsiFileHash</c> table.</summary>
    public static readonly TableDefinition MsiFileHash = new("MsiFileHash",
        Col("File_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "File", keyColumn: 1),
        Col("Options", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("HashPart1", ColumnType.Long, 0, null),
        Col("HashPart2", ColumnType.Long, 0, null),
        Col("HashPart3", ColumnType.Long, 0, null),
        Col("HashPart4", ColumnType.Long, 0, null));

    /// <summary>The <c>Media</c> table.</summary>
    public static readonly TableDefinition Media = new("Media",
        Col("DiskId", ColumnType.Short, 0, null, pk: true, min: 1, max: 32767),
        Col("LastSequence", ColumnType.Long, 0, null, min: 0, max: 2147483647),
        Col("DiskPrompt", ColumnType.Char, 64, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Cabinet", ColumnType.Char, 255, ColumnCategory.Cabinet, nullable: true),
        Col("VolumeLabel", ColumnType.Char, 32, ColumnCategory.Text, nullable: true),
        Col("Source", ColumnType.Char, 72, ColumnCategory.Property, nullable: true));

    /// <summary>The <c>Registry</c> table.</summary>
    public static readonly TableDefinition Registry = new("Registry",
        Col("Registry", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Root", ColumnType.Short, 0, null, min: -1, max: 3),
        Col("Key", ColumnType.Char, 255, ColumnCategory.RegPath, localizable: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Value", ColumnType.LongChar, 0, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>RemoveRegistry</c> table.</summary>
    public static readonly TableDefinition RemoveRegistry = new("RemoveRegistry",
        Col("RemoveRegistry", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Root", ColumnType.Short, 0, null, min: -1, max: 3),
        Col("Key", ColumnType.Char, 255, ColumnCategory.RegPath, localizable: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>Shortcut</c> table.</summary>
    public static readonly TableDefinition Shortcut = new("Shortcut",
        Col("Shortcut", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Directory_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Directory", keyColumn: 1),
        Col("Name", ColumnType.Char, 128, ColumnCategory.Filename, localizable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("Target", ColumnType.Char, 72, ColumnCategory.Shortcut),
        Col("Arguments", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Hotkey", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("Icon_", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Icon", keyColumn: 1),
        Col("IconIndex", ColumnType.Short, 0, null, nullable: true, min: -32767, max: 32767),
        Col("ShowCmd", ColumnType.Short, 0, null, nullable: true, set: "1;3;7"),
        Col("WkDir", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("DisplayResourceDLL", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("DisplayResourceId", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("DescriptionResourceDLL", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("DescriptionResourceId", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767));

    /// <summary>The <c>Environment</c> table.</summary>
    public static readonly TableDefinition Environment = new("Environment",
        Col("Environment", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Text, localizable: true),
        Col("Value", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>CreateFolder</c> table.</summary>
    public static readonly TableDefinition CreateFolder = new("CreateFolder",
        Col("Directory_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Directory", keyColumn: 1),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>RemoveFile</c> table.</summary>
    public static readonly TableDefinition RemoveFile = new("RemoveFile",
        Col("FileKey", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.WildCardFilename, nullable: true, localizable: true),
        Col("DirProperty", ColumnType.Char, 72, ColumnCategory.Identifier),
        Col("InstallMode", ColumnType.Short, 0, null, set: "1;2;3"));

    /// <summary>The <c>ServiceInstall</c> table.</summary>
    public static readonly TableDefinition ServiceInstall = new("ServiceInstall",
        Col("ServiceInstall", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted),
        Col("DisplayName", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("ServiceType", ColumnType.Long, 0, null, min: -2147483647, max: 2147483647),
        Col("StartType", ColumnType.Long, 0, null, min: 0, max: 4),
        Col("ErrorControl", ColumnType.Long, 0, null, min: -2147483647, max: 2147483647),
        Col("LoadOrderGroup", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Dependencies", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("StartName", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Password", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Arguments", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true));

    /// <summary>The <c>ServiceControl</c> table.</summary>
    public static readonly TableDefinition ServiceControl = new("ServiceControl",
        Col("ServiceControl", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, localizable: true),
        Col("Event", ColumnType.Short, 0, null, min: 0, max: 187),
        Col("Arguments", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Wait", ColumnType.Short, 0, null, nullable: true, min: 0, max: 1),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>MsiServiceConfig</c> table.</summary>
    public static readonly TableDefinition MsiServiceConfig = new("MsiServiceConfig",
        Col("MsiServiceConfig", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, localizable: true),
        Col("Event", ColumnType.Short, 0, null, min: 0, max: 7),
        Col("ConfigType", ColumnType.Short, 0, null, min: -32767, max: 32767),
        Col("Argument", ColumnType.LongChar, 0, ColumnCategory.Formatted, nullable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>MsiServiceConfigFailureActions</c> table.</summary>
    public static readonly TableDefinition MsiServiceConfigFailureActions = new("MsiServiceConfigFailureActions",
        Col("MsiServiceConfigFailureActions", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, localizable: true),
        Col("Event", ColumnType.Short, 0, null, min: 0, max: 7),
        Col("ResetPeriod", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("RebootMessage", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Command", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Actions", ColumnType.LongChar, 0, ColumnCategory.Text, nullable: true),
        Col("DelayActions", ColumnType.LongChar, 0, ColumnCategory.Text, nullable: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>Upgrade</c> table.</summary>
    public static readonly TableDefinition Upgrade = new("Upgrade",
        Col("UpgradeCode", ColumnType.Char, 38, ColumnCategory.Guid, pk: true),
        Col("VersionMin", ColumnType.Char, 20, ColumnCategory.Text, pk: true, nullable: true),
        Col("VersionMax", ColumnType.Char, 20, ColumnCategory.Text, pk: true, nullable: true),
        Col("Language", ColumnType.Char, 255, ColumnCategory.Language, pk: true, nullable: true),
        Col("Attributes", ColumnType.Long, 0, null, pk: true, min: 0, max: 2147483647),
        Col("Remove", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("ActionProperty", ColumnType.Char, 72, ColumnCategory.UpperCase));

    /// <summary>The <c>LaunchCondition</c> table.</summary>
    public static readonly TableDefinition LaunchCondition = new("LaunchCondition",
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, pk: true),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Formatted, localizable: true));

    /// <summary>The <c>CustomAction</c> table.</summary>
    public static readonly TableDefinition CustomAction = new("CustomAction",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Type", ColumnType.Short, 0, null, min: 1, max: 32767),
        Col("Source", ColumnType.Char, 72, ColumnCategory.CustomSource, nullable: true),
        Col("Target", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("ExtendedType", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647));

    /// <summary>The <c>Binary</c> table.</summary>
    public static readonly TableDefinition Binary = new("Binary",
        Col("Name", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Data", ColumnType.Object, 0, ColumnCategory.Binary));

    /// <summary>The <c>Icon</c> table.</summary>
    public static readonly TableDefinition Icon = new("Icon",
        Col("Name", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Data", ColumnType.Object, 0, ColumnCategory.Binary));

    /// <summary>The <c>InstallExecuteSequence</c> table.</summary>
    public static readonly TableDefinition InstallExecuteSequence = new("InstallExecuteSequence",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: -4, max: 32767));

    /// <summary>The <c>InstallUISequence</c> table.</summary>
    public static readonly TableDefinition InstallUISequence = new("InstallUISequence",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: -4, max: 32767));

    /// <summary>The <c>AdminExecuteSequence</c> table.</summary>
    public static readonly TableDefinition AdminExecuteSequence = new("AdminExecuteSequence",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: -4, max: 32767));

    /// <summary>The <c>AdminUISequence</c> table.</summary>
    public static readonly TableDefinition AdminUISequence = new("AdminUISequence",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: -4, max: 32767));

    /// <summary>The <c>AdvtExecuteSequence</c> table.</summary>
    public static readonly TableDefinition AdvtExecuteSequence = new("AdvtExecuteSequence",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: -4, max: 32767));

    /// <summary>The <c>AppSearch</c> table.</summary>
    public static readonly TableDefinition AppSearch = new("AppSearch",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Signature_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Signature;RegLocator;IniLocator;DrLocator;CompLocator", keyColumn: 1));

    /// <summary>The <c>Signature</c> table.</summary>
    public static readonly TableDefinition Signature = new("Signature",
        Col("Signature", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Text),
        Col("MinVersion", ColumnType.Char, 20, ColumnCategory.Text, nullable: true),
        Col("MaxVersion", ColumnType.Char, 20, ColumnCategory.Text, nullable: true),
        Col("MinSize", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("MaxSize", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("MinDate", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("MaxDate", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("Languages", ColumnType.Char, 255, ColumnCategory.Language, nullable: true));

    /// <summary>The <c>RegLocator</c> table.</summary>
    public static readonly TableDefinition RegLocator = new("RegLocator",
        Col("Signature_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Root", ColumnType.Short, 0, null, min: 0, max: 3),
        Col("Key", ColumnType.Char, 255, ColumnCategory.RegPath),
        Col("Name", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Type", ColumnType.Short, 0, null, nullable: true, min: 0, max: 18));

    /// <summary>The <c>CompLocator</c> table.</summary>
    public static readonly TableDefinition CompLocator = new("CompLocator",
        Col("Signature_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("ComponentId", ColumnType.Char, 38, ColumnCategory.Guid),
        Col("Type", ColumnType.Short, 0, null, nullable: true, min: 0, max: 1));

    /// <summary>The <c>DrLocator</c> table.</summary>
    public static readonly TableDefinition DrLocator = new("DrLocator",
        Col("Signature_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Parent", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, nullable: true),
        Col("Path", ColumnType.Char, 255, ColumnCategory.AnyPath, pk: true, nullable: true),
        Col("Depth", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767));

    /// <summary>The <c>IniLocator</c> table.</summary>
    public static readonly TableDefinition IniLocator = new("IniLocator",
        Col("Signature_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Filename),
        Col("Section", ColumnType.Char, 96, ColumnCategory.Text),
        Col("Key", ColumnType.Char, 128, ColumnCategory.Text),
        Col("Field", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("Type", ColumnType.Short, 0, null, nullable: true, min: 0, max: 2));

    /// <summary>The <c>IniFile</c> table.</summary>
    public static readonly TableDefinition IniFile = new("IniFile",
        Col("IniFile", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Filename, localizable: true),
        Col("DirProperty", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("Section", ColumnType.Char, 96, ColumnCategory.Formatted, localizable: true),
        Col("Key", ColumnType.Char, 128, ColumnCategory.Formatted, localizable: true),
        Col("Value", ColumnType.Char, 255, ColumnCategory.Formatted, localizable: true),
        Col("Action", ColumnType.Short, 0, null, set: "0;1;3"),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>RemoveIniFile</c> table.</summary>
    public static readonly TableDefinition RemoveIniFile = new("RemoveIniFile",
        Col("RemoveIniFile", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Filename, localizable: true),
        Col("DirProperty", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("Section", ColumnType.Char, 96, ColumnCategory.Formatted, localizable: true),
        Col("Key", ColumnType.Char, 128, ColumnCategory.Formatted, localizable: true),
        Col("Value", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Action", ColumnType.Short, 0, null, set: "2;4"),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1));

    /// <summary>The <c>ProgId</c> table.</summary>
    public static readonly TableDefinition ProgId = new("ProgId",
        Col("ProgId", ColumnType.Char, 255, ColumnCategory.Text, pk: true),
        Col("ProgId_Parent", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, keyTable: "ProgId", keyColumn: 1),
        Col("Class_", ColumnType.Char, 38, ColumnCategory.Guid, nullable: true, keyTable: "Class", keyColumn: 1),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Icon_", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Icon", keyColumn: 1),
        Col("IconIndex", ColumnType.Short, 0, null, nullable: true, min: -32767, max: 32767));

    /// <summary>The <c>Extension</c> table.</summary>
    public static readonly TableDefinition Extension = new("Extension",
        Col("Extension", ColumnType.Char, 255, ColumnCategory.Text, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Component", keyColumn: 1),
        Col("ProgId_", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, keyTable: "ProgId", keyColumn: 1),
        Col("MIME_", ColumnType.Char, 64, ColumnCategory.Text, nullable: true, keyTable: "MIME", keyColumn: 1),
        Col("Feature_", ColumnType.Char, 38, ColumnCategory.Identifier, keyTable: "Feature", keyColumn: 1));

    /// <summary>The <c>Verb</c> table.</summary>
    public static readonly TableDefinition Verb = new("Verb",
        Col("Extension_", ColumnType.Char, 255, ColumnCategory.Text, pk: true, keyTable: "Extension", keyColumn: 1),
        Col("Verb", ColumnType.Char, 32, ColumnCategory.Text, pk: true),
        Col("Sequence", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767),
        Col("Command", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Argument", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true, localizable: true));

    /// <summary>The <c>MIME</c> table.</summary>
    public static readonly TableDefinition MIME = new("MIME",
        Col("ContentType", ColumnType.Char, 64, ColumnCategory.Text, pk: true),
        Col("Extension_", ColumnType.Char, 255, ColumnCategory.Text, keyTable: "Extension", keyColumn: 1),
        Col("CLSID", ColumnType.Char, 38, ColumnCategory.Guid, nullable: true));

    /// <summary>The <c>Class</c> table.</summary>
    public static readonly TableDefinition Class = new("Class",
        Col("CLSID", ColumnType.Char, 38, ColumnCategory.Guid, pk: true),
        Col("Context", ColumnType.Char, 32, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Component", keyColumn: 1),
        Col("ProgId_Default", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, keyTable: "ProgId", keyColumn: 1),
        Col("Description", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true),
        Col("AppId_", ColumnType.Char, 38, ColumnCategory.Guid, nullable: true, keyTable: "AppId", keyColumn: 1),
        Col("FileTypeMask", ColumnType.Char, 255, ColumnCategory.Text, nullable: true),
        Col("Icon_", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Icon", keyColumn: 1),
        Col("IconIndex", ColumnType.Short, 0, null, nullable: true, min: -32767, max: 32767),
        Col("DefInprocHandler", ColumnType.Char, 32, ColumnCategory.Filename, nullable: true, set: "1;2;3"),
        Col("Argument", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("Feature_", ColumnType.Char, 38, ColumnCategory.Identifier, keyTable: "Feature", keyColumn: 1),
        Col("Attributes", ColumnType.Short, 0, null, nullable: true, max: 32767));

    /// <summary>The <c>TypeLib</c> table.</summary>
    public static readonly TableDefinition TypeLib = new("TypeLib",
        Col("LibID", ColumnType.Char, 38, ColumnCategory.Guid, pk: true),
        Col("Language", ColumnType.Short, 0, null, pk: true, min: 0, max: 32767),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Component", keyColumn: 1),
        Col("Version", ColumnType.Long, 0, null, nullable: true, min: 0, max: 16777215),
        Col("Description", ColumnType.Char, 128, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Directory_", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Directory", keyColumn: 1),
        Col("Feature_", ColumnType.Char, 38, ColumnCategory.Identifier, keyTable: "Feature", keyColumn: 1),
        Col("Cost", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647));

    /// <summary>The <c>AppId</c> table.</summary>
    public static readonly TableDefinition AppId = new("AppId",
        Col("AppId", ColumnType.Char, 38, ColumnCategory.Guid, pk: true),
        Col("RemoteServerName", ColumnType.Char, 255, ColumnCategory.Formatted, nullable: true),
        Col("LocalService", ColumnType.Char, 255, ColumnCategory.Text, nullable: true),
        Col("ServiceParameters", ColumnType.Char, 255, ColumnCategory.Text, nullable: true),
        Col("DllSurrogate", ColumnType.Char, 255, ColumnCategory.Text, nullable: true),
        Col("ActivateAtStorage", ColumnType.Short, 0, null, nullable: true, min: 0, max: 1),
        Col("RunAsInteractiveUser", ColumnType.Short, 0, null, nullable: true, min: 0, max: 1));

    /// <summary>The <c>Font</c> table.</summary>
    public static readonly TableDefinition Font = new("Font",
        Col("File_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "File", keyColumn: 1),
        Col("FontTitle", ColumnType.Char, 128, ColumnCategory.Text, nullable: true));

    /// <summary>The <c>LockPermissions</c> table.</summary>
    public static readonly TableDefinition LockPermissions = new("LockPermissions",
        Col("LockObject", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Table", ColumnType.Char, 32, ColumnCategory.Identifier, pk: true, set: "Directory;File;Registry"),
        Col("Domain", ColumnType.Char, 255, ColumnCategory.Formatted, pk: true, nullable: true),
        Col("User", ColumnType.Char, 255, ColumnCategory.Formatted, pk: true),
        Col("Permission", ColumnType.Long, 0, null, nullable: true, min: -2147483647, max: 2147483647));

    /// <summary>The <c>MsiLockPermissionsEx</c> table.</summary>
    public static readonly TableDefinition MsiLockPermissionsEx = new("MsiLockPermissionsEx",
        Col("MsiLockPermissionsEx", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("LockObject", ColumnType.Char, 72, ColumnCategory.Identifier),
        Col("Table", ColumnType.Char, 32, ColumnCategory.Identifier, set: "CreateFolder;File;Registry;ServiceInstall"),
        Col("SDDLText", ColumnType.LongChar, 0, ColumnCategory.FormattedSDDLText),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, nullable: true));

    /// <summary>The <c>MsiEmbeddedUI</c> table.</summary>
    public static readonly TableDefinition MsiEmbeddedUI = new("MsiEmbeddedUI",
        Col("MsiEmbeddedUI", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FileName", ColumnType.Char, 255, ColumnCategory.Text, localizable: true),
        Col("Attributes", ColumnType.Short, 0, null, set: "0;1;2;3"),
        Col("MessageFilter", ColumnType.Long, 0, null, nullable: true),
        Col("Data", ColumnType.Object, 0, ColumnCategory.Binary));

    /// <summary>The <c>MsiShortcutProperty</c> table.</summary>
    public static readonly TableDefinition MsiShortcutProperty = new("MsiShortcutProperty",
        Col("MsiShortcutProperty", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Shortcut_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Shortcut", keyColumn: 1),
        Col("PropertyKey", ColumnType.LongChar, 0, ColumnCategory.Formatted),
        Col("PropVariantValue", ColumnType.LongChar, 0, ColumnCategory.Formatted));

    /// <summary>The <c>ReserveCost</c> table.</summary>
    public static readonly TableDefinition ReserveCost = new("ReserveCost",
        Col("ReserveKey", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("ReserveFolder", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("ReserveLocal", ColumnType.Long, 0, null, min: 0, max: 2147483647),
        Col("ReserveSource", ColumnType.Long, 0, null, min: 0, max: 2147483647));

    /// <summary>The <c>DuplicateFile</c> table.</summary>
    public static readonly TableDefinition DuplicateFile = new("DuplicateFile",
        Col("FileKey", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("File_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "File", keyColumn: 1),
        Col("DestName", ColumnType.Char, 255, ColumnCategory.Filename, nullable: true, localizable: true),
        Col("DestFolder", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true));

    /// <summary>The <c>MoveFile</c> table.</summary>
    public static readonly TableDefinition MoveFile = new("MoveFile",
        Col("FileKey", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Component_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "Component", keyColumn: 1),
        Col("SourceName", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true),
        Col("DestName", ColumnType.Char, 255, ColumnCategory.Filename, nullable: true, localizable: true),
        Col("SourceFolder", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("DestFolder", ColumnType.Char, 72, ColumnCategory.Identifier),
        Col("Options", ColumnType.Short, 0, null, min: 0, max: 1));

    /// <summary>The <c>Error</c> table.</summary>
    public static readonly TableDefinition Error = new("Error",
        Col("Error", ColumnType.Short, 0, null, pk: true, min: 0, max: 32767),
        Col("Message", ColumnType.LongChar, 0, ColumnCategory.Template, nullable: true, localizable: true));

    /// <summary>The <c>ActionText</c> table.</summary>
    public static readonly TableDefinition ActionText = new("ActionText",
        Col("Action", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Description", ColumnType.LongChar, 0, ColumnCategory.Text, nullable: true, localizable: true),
        Col("Template", ColumnType.LongChar, 0, ColumnCategory.Template, nullable: true, localizable: true));

    /// <summary>The <c>UIText</c> table.</summary>
    public static readonly TableDefinition UIText = new("UIText",
        Col("Key", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Text", ColumnType.Char, 255, ColumnCategory.Text, nullable: true, localizable: true));

    /// <summary>The <c>Dialog</c> table.</summary>
    public static readonly TableDefinition Dialog = new("Dialog",
        Col("Dialog", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("HCentering", ColumnType.Short, 0, null, min: 0, max: 100),
        Col("VCentering", ColumnType.Short, 0, null, min: 0, max: 100),
        Col("Width", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Height", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Attributes", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("Title", ColumnType.Char, 128, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Control_First", ColumnType.Char, 50, ColumnCategory.Identifier, keyTable: "Control", keyColumn: 2),
        Col("Control_Default", ColumnType.Char, 50, ColumnCategory.Identifier, nullable: true, keyTable: "Control", keyColumn: 2),
        Col("Control_Cancel", ColumnType.Char, 50, ColumnCategory.Identifier, nullable: true, keyTable: "Control", keyColumn: 2));

    /// <summary>The <c>Control</c> table.</summary>
    public static readonly TableDefinition Control = new("Control",
        Col("Dialog_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Dialog", keyColumn: 1),
        Col("Control", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true),
        Col("Type", ColumnType.Char, 20, ColumnCategory.Identifier),
        Col("X", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Y", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Width", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Height", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Attributes", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true),
        Col("Text", ColumnType.LongChar, 0, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Control_Next", ColumnType.Char, 50, ColumnCategory.Identifier, nullable: true, keyTable: "Control", keyColumn: 2),
        Col("Help", ColumnType.Char, 50, ColumnCategory.Text, nullable: true, localizable: true));

    /// <summary>The <c>ControlEvent</c> table.</summary>
    public static readonly TableDefinition ControlEvent = new("ControlEvent",
        Col("Dialog_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Dialog", keyColumn: 1),
        Col("Control_", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true, keyTable: "Control", keyColumn: 2),
        Col("Event", ColumnType.Char, 50, ColumnCategory.Formatted, pk: true),
        Col("Argument", ColumnType.Char, 255, ColumnCategory.Formatted, pk: true),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, pk: true, nullable: true),
        Col("Ordering", ColumnType.Short, 0, null, nullable: true, min: 0, max: 2147483647));

    /// <summary>The <c>ControlCondition</c> table.</summary>
    public static readonly TableDefinition ControlCondition = new("ControlCondition",
        Col("Dialog_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Dialog", keyColumn: 1),
        Col("Control_", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true, keyTable: "Control", keyColumn: 2),
        Col("Action", ColumnType.Char, 50, ColumnCategory.Text, pk: true, set: "Default;Disable;Enable;Hide;Show"),
        Col("Condition", ColumnType.Char, 255, ColumnCategory.Condition, pk: true));

    /// <summary>The <c>EventMapping</c> table.</summary>
    public static readonly TableDefinition EventMapping = new("EventMapping",
        Col("Dialog_", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true, keyTable: "Dialog", keyColumn: 1),
        Col("Control_", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true, keyTable: "Control", keyColumn: 2),
        Col("Event", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true),
        Col("Attribute", ColumnType.Char, 50, ColumnCategory.Identifier));

    /// <summary>The <c>TextStyle</c> table.</summary>
    public static readonly TableDefinition TextStyle = new("TextStyle",
        Col("TextStyle", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("FaceName", ColumnType.Char, 32, ColumnCategory.Text),
        Col("Size", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Color", ColumnType.Long, 0, null, nullable: true, min: 0, max: 16777215),
        Col("StyleBits", ColumnType.Short, 0, null, nullable: true, min: 0, max: 15));

    /// <summary>The <c>RadioButton</c> table.</summary>
    public static readonly TableDefinition RadioButton = new("RadioButton",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Order", ColumnType.Short, 0, null, pk: true, min: 1, max: 32767),
        Col("Value", ColumnType.Char, 64, ColumnCategory.Formatted),
        Col("X", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Y", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Width", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Height", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Text", ColumnType.LongChar, 0, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Help", ColumnType.Char, 50, ColumnCategory.Text, nullable: true, localizable: true));

    /// <summary>The <c>CheckBox</c> table.</summary>
    public static readonly TableDefinition CheckBox = new("CheckBox",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Value", ColumnType.Char, 64, ColumnCategory.Formatted, nullable: true));

    /// <summary>The <c>ListBox</c> table.</summary>
    public static readonly TableDefinition ListBox = new("ListBox",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Order", ColumnType.Short, 0, null, pk: true, min: 1, max: 32767),
        Col("Value", ColumnType.Char, 64, ColumnCategory.Formatted),
        Col("Text", ColumnType.Char, 64, ColumnCategory.Formatted, nullable: true, localizable: true));

    /// <summary>The <c>ComboBox</c> table.</summary>
    public static readonly TableDefinition ComboBox = new("ComboBox",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Order", ColumnType.Short, 0, null, pk: true, min: 1, max: 32767),
        Col("Value", ColumnType.Char, 64, ColumnCategory.Formatted),
        Col("Text", ColumnType.Char, 64, ColumnCategory.Text, nullable: true, localizable: true));

    /// <summary>The <c>ListView</c> table.</summary>
    public static readonly TableDefinition ListView = new("ListView",
        Col("Property", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("Order", ColumnType.Short, 0, null, pk: true, min: 1, max: 32767),
        Col("Value", ColumnType.Char, 64, ColumnCategory.Formatted),
        Col("Text", ColumnType.Char, 64, ColumnCategory.Formatted, nullable: true, localizable: true),
        Col("Binary_", ColumnType.Char, 72, ColumnCategory.Identifier, nullable: true, keyTable: "Binary", keyColumn: 1));

    /// <summary>The <c>Billboard</c> table.</summary>
    public static readonly TableDefinition Billboard = new("Billboard",
        Col("Billboard", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true),
        Col("Feature_", ColumnType.Char, 38, ColumnCategory.Identifier, keyTable: "Feature", keyColumn: 1),
        Col("Action", ColumnType.Char, 50, ColumnCategory.Identifier, nullable: true),
        Col("Ordering", ColumnType.Short, 0, null, nullable: true, min: 0, max: 32767));

    /// <summary>The <c>BBControl</c> table.</summary>
    public static readonly TableDefinition BBControl = new("BBControl",
        Col("Billboard_", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true, keyTable: "Billboard", keyColumn: 1),
        Col("BBControl", ColumnType.Char, 50, ColumnCategory.Identifier, pk: true),
        Col("Type", ColumnType.Char, 50, ColumnCategory.Identifier),
        Col("X", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Y", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Width", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Height", ColumnType.Short, 0, null, min: 0, max: 32767),
        Col("Attributes", ColumnType.Long, 0, null, nullable: true, min: 0, max: 2147483647),
        Col("Text", ColumnType.Char, 50, ColumnCategory.Text, nullable: true, localizable: true));

    /// <summary>The <c>MsiPatchCertificate</c> table.</summary>
    public static readonly TableDefinition MsiPatchCertificate = new("MsiPatchCertificate",
        Col("PatchCertificate", ColumnType.Char, 72, ColumnCategory.Identifier, pk: true),
        Col("DigitalCertificate_", ColumnType.Char, 72, ColumnCategory.Identifier, keyTable: "MsiDigitalCertificate", keyColumn: 1));

    /// <summary>All standard tables, in creation order.</summary>
    public static readonly IReadOnlyList<TableDefinition> All = new TableDefinition[]
    {
        Validation,
        Property,
        Directory,
        Feature,
        FeatureComponents,
        Component,
        File,
        MsiFileHash,
        Media,
        Registry,
        RemoveRegistry,
        Shortcut,
        Environment,
        CreateFolder,
        RemoveFile,
        ServiceInstall,
        ServiceControl,
        MsiServiceConfig,
        MsiServiceConfigFailureActions,
        Upgrade,
        LaunchCondition,
        CustomAction,
        Binary,
        Icon,
        InstallExecuteSequence,
        InstallUISequence,
        AdminExecuteSequence,
        AdminUISequence,
        AdvtExecuteSequence,
        AppSearch,
        Signature,
        RegLocator,
        CompLocator,
        DrLocator,
        IniLocator,
        IniFile,
        RemoveIniFile,
        ProgId,
        Extension,
        Verb,
        MIME,
        Class,
        TypeLib,
        AppId,
        Font,
        LockPermissions,
        MsiLockPermissionsEx,
        MsiEmbeddedUI,
        MsiShortcutProperty,
        ReserveCost,
        DuplicateFile,
        MoveFile,
        Error,
        ActionText,
        UIText,
        Dialog,
        Control,
        ControlEvent,
        ControlCondition,
        EventMapping,
        TextStyle,
        RadioButton,
        CheckBox,
        ListBox,
        ComboBox,
        ListView,
        Billboard,
        BBControl,
        MsiPatchCertificate,
    };

    private static ColumnDefinition Col(string name, ColumnType type, int size, ColumnCategory? category = null,
        bool pk = false, bool nullable = false, bool localizable = false, long? min = null, long? max = null,
        string? keyTable = null, int? keyColumn = null, string? set = null) =>
        new(name, type, size, nullable, pk, localizable, min, max, keyTable, keyColumn, category, set);
}
