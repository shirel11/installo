using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Msi.Schema;

public class MsiTablesTests
{
    // Foreign keys that point at tables outside MsiTables.All (documented exceptions).
    private static readonly HashSet<string> ExternalKeyTables = new(StringComparer.Ordinal)
    {
        "MsiDigitalCertificate", // MsiPatchCertificate.DigitalCertificate_ (patching table, not modelled)
        "Condition",             // not modelled
        "ODBCDataSource",        // Component.KeyPath may reference an ODBC data source (not modelled)
    };

    public static TheoryData<string> TableNames()
    {
        var data = new TheoryData<string>();
        foreach (var t in MsiTables.All)
        {
            data.Add(t.Name);
        }

        return data;
    }

    private static TableDefinition Get(string name) => MsiTables.All.Single(t => t.Name == name);

    [Fact]
    public void AllContainsEveryRequestedTable_WithUniqueNames()
    {
        Assert.Equal(MsiTables.All.Count, MsiTables.All.Select(t => t.Name).Distinct().Count());
        foreach (var name in new[]
        {
            "_Validation", "Property", "Directory", "Feature", "FeatureComponents", "Component", "File", "MsiFileHash",
            "Media", "Registry", "RemoveRegistry", "Shortcut", "Environment", "CreateFolder", "RemoveFile",
            "ServiceInstall", "ServiceControl", "MsiServiceConfig", "MsiServiceConfigFailureActions", "Upgrade",
            "LaunchCondition", "CustomAction", "Binary", "Icon", "InstallExecuteSequence", "InstallUISequence",
            "AdminExecuteSequence", "AdminUISequence", "AdvtExecuteSequence", "AppSearch", "Signature", "RegLocator",
            "CompLocator", "DrLocator", "IniFile", "ProgId", "Extension", "Verb", "MIME", "Class", "TypeLib", "AppId",
            "Font", "LockPermissions", "MsiLockPermissionsEx", "MsiEmbeddedUI", "MsiShortcutProperty", "ReserveCost",
            "DuplicateFile", "MoveFile", "Error", "ActionText", "UIText", "Dialog", "Control", "ControlEvent",
            "ControlCondition", "EventMapping", "TextStyle", "RadioButton", "CheckBox", "ListBox", "ComboBox",
            "ListView", "Billboard", "BBControl", "MsiPatchCertificate",
        })
        {
            Assert.Contains(MsiTables.All, t => t.Name == name);
        }
    }

    [Theory]
    [MemberData(nameof(TableNames))]
    public void Table_HasUniqueColumnsAndAPrimaryKey(string name)
    {
        var table = Get(name);
        Assert.Equal(table.Columns.Count, table.Columns.Select(c => c.Name).Distinct().Count());
        Assert.Contains(table.Columns, c => c.PrimaryKey);
        Assert.Single(new[] { table.ToCreateSql() }, s => s.Split("PRIMARY KEY").Length == 2);
    }

    [Theory]
    [MemberData(nameof(TableNames))]
    public void Table_ValidationRowCountEqualsColumnCount(string name)
    {
        var table = Get(name);
        var rows = table.ValidationRows();
        Assert.Equal(table.Columns.Count, rows.Count);
        Assert.All(rows, r => Assert.Equal(name, r.Table));
        Assert.Equal(table.Columns.Select(c => c.Name), rows.Select(r => r.Column));
    }

    [Theory]
    [MemberData(nameof(TableNames))]
    public void Table_ForeignKeysReferenceKnownTables(string name)
    {
        var names = MsiTables.All.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var c in Get(name).Columns.Where(c => c.KeyTable is not null))
        {
            Assert.NotNull(c.KeyColumn);
            foreach (var target in c.KeyTable!.Split(';'))
            {
                Assert.True(
                    names.Contains(target) || ExternalKeyTables.Contains(target),
                    $"{name}.{c.Name} references unknown table {target}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(TableNames))]
    public void Table_ColumnsAreWellFormed(string name)
    {
        foreach (var c in Get(name).Columns)
        {
            Assert.Equal(c.Type == ColumnType.Char, c.Size > 0);
            Assert.True(c.Type is ColumnType.Char or ColumnType.LongChar || !c.Localizable);
            Assert.True(c.Type is not ColumnType.Object || !c.PrimaryKey);
        }
    }

    [Fact]
    public void CreateSql_File()
    {
        Assert.Equal(
            "CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, "
            + "`FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), "
            + "`Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)",
            MsiTables.File.ToCreateSql());
    }

    [Fact]
    public void CreateSql_Component()
    {
        Assert.Equal(
            "CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), "
            + "`Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), "
            + "`KeyPath` CHAR(72) PRIMARY KEY `Component`)",
            MsiTables.Component.ToCreateSql());
    }

    [Fact]
    public void CreateSql_Registry()
    {
        Assert.Equal(
            "CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, "
            + "`Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` LONGCHAR LOCALIZABLE, "
            + "`Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)",
            MsiTables.Registry.ToCreateSql());
    }

    [Fact]
    public void CreateSql_Validation_UsesCompositePrimaryKey()
    {
        Assert.Equal(
            "CREATE TABLE `_Validation` (`Table` CHAR(32) NOT NULL, `Column` CHAR(32) NOT NULL, "
            + "`Nullable` CHAR(4) NOT NULL, `MinValue` LONG, `MaxValue` LONG, `KeyTable` CHAR(255), "
            + "`KeyColumn` SHORT, `Category` CHAR(32), `Set` CHAR(255), `Description` CHAR(255) "
            + "PRIMARY KEY `Table`, `Column`)",
            MsiTables.Validation.ToCreateSql());
    }

    [Fact]
    public void ValidationRows_CarryMetadata()
    {
        var row = MsiTables.File.ValidationRows().Single(r => r.Column == "Version");
        Assert.Equal("Y", row.Nullable);
        Assert.Equal("File", row.KeyTable);
        Assert.Equal(1, row.KeyColumn);
        Assert.Equal("Version", row.Category);
        Assert.Equal("N", MsiTables.File.ValidationRows().Single(r => r.Column == "File").Nullable);
    }
}
