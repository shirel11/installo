using System.Text.Json;
using Installo.Studio.Documents;
using Installo.Studio.Protocol;

namespace Installo.Studio.Tests;

public class WebMessageParserTests
{
    [Fact]
    public void Ready() => Assert.IsType<ReadyMessage>(WebMessageParser.Parse("""{"type":"ready"}"""));

    [Fact]
    public void ApplyEdits_Valid()
    {
        var m = Assert.IsType<ApplyEditsMessage>(WebMessageParser.Parse("""{"type":"applyEdits","version":3,"edits":[{"offset":1,"length":2,"text":"x"},{"offset":5,"length":0,"text":""}]}"""));
        Assert.Equal(3, m.Version);
        Assert.Equal([new TextEdit(1, 2, "x"), new TextEdit(5, 0, "")], m.Edits);
    }

    [Theory]
    [InlineData("""{"type":"applyEdits","version":"3","edits":[]}""")]
    [InlineData("""{"type":"applyEdits","version":3}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":{}}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[{"offset":1.5,"length":0,"text":""}]}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[{"offset":-1,"length":0,"text":""}]}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[{"offset":0,"length":-2,"text":""}]}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[{"offset":0,"length":0}]}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[{"offset":0,"length":0,"text":5}]}""")]
    [InlineData("""{"type":"applyEdits","version":3,"edits":[1]}""")]
    [InlineData("""{"type":"applyEdits","version":99999999999,"edits":[]}""")]
    public void ApplyEdits_Invalid(string json) => Assert.Null(WebMessageParser.Parse(json));

    [Fact]
    public void Rpc_KeepsTheIdAndParams()
    {
        var m = Assert.IsType<RpcMessage>(WebMessageParser.Parse("""{"type":"rpc","id":7,"method":"installo/build","params":{"noSign":true}}"""));
        Assert.Equal(7, m.Id.GetInt32());
        Assert.Equal("installo/build", m.Method);
        Assert.True(m.Params!.Value.GetProperty("noSign").GetBoolean());

        var s = Assert.IsType<RpcMessage>(WebMessageParser.Parse("""{"type":"rpc","id":"abc","method":"x"}"""));
        Assert.Equal("abc", s.Id.GetString());
        Assert.Null(s.Params);
    }

    [Theory]
    [InlineData("""{"type":"rpc","method":"x"}""")]
    [InlineData("""{"type":"rpc","id":{},"method":"x"}""")]
    [InlineData("""{"type":"rpc","id":1}""")]
    [InlineData("""{"type":"rpc","id":1,"method":""}""")]
    [InlineData("""{"type":"rpc","id":1,"method":5}""")]
    public void Rpc_Invalid(string json) => Assert.Null(WebMessageParser.Parse(json));

    [Fact]
    public void OpenFile() => Assert.Equal(new OpenFileMessage("a/b.txt"), WebMessageParser.Parse("""{"type":"openFile","path":"a/b.txt"}"""));

    [Fact]
    public void OpenFile_NeedsAStringPath() => Assert.Null(WebMessageParser.Parse("""{"type":"openFile","path":3}"""));

    [Fact]
    public void PickFiles()
    {
        var m = Assert.IsType<PickFilesMessage>(WebMessageParser.Parse("""{"type":"pickFiles","id":2,"kind":"folder","multiple":true}"""));
        Assert.True(m.Folder);
        Assert.True(m.Multiple);
        var f = Assert.IsType<PickFilesMessage>(WebMessageParser.Parse("""{"type":"pickFiles","id":2,"kind":"file"}"""));
        Assert.False(f.Folder);
        Assert.False(f.Multiple);
    }

    [Fact]
    public void PickFiles_KeepsOnlyCleanExtensions()
    {
        var m = Assert.IsType<PickFilesMessage>(WebMessageParser.Parse("""{"type":"pickFiles","id":2,"kind":"file","accept":["PNG","ico","*.exe","a|b",3,"toolongextension"]}"""));
        Assert.Equal(["png", "ico"], m.Accept);
        var none = Assert.IsType<PickFilesMessage>(WebMessageParser.Parse("""{"type":"pickFiles","id":2,"kind":"file"}"""));
        Assert.Empty(none.Accept ?? []);
    }

    [Theory]
    [InlineData("""{"type":"pickFiles","id":2,"kind":"drive"}""")]
    [InlineData("""{"type":"pickFiles","kind":"file"}""")]
    public void PickFiles_Invalid(string json) => Assert.Null(WebMessageParser.Parse(json));

    [Fact]
    public void RevealText() => Assert.Equal(new RevealTextMessage(12), WebMessageParser.Parse("""{"type":"revealText","offset":12}"""));

    [Fact]
    public void Log_DefaultsTheLevel()
    {
        Assert.Equal(new LogMessage("info", "hi"), WebMessageParser.Parse("""{"type":"log","message":"hi"}"""));
        Assert.Equal(new LogMessage("warn", "hi"), WebMessageParser.Parse("""{"type":"log","level":"warn","message":"hi"}"""));
    }

    [Theory]
    [InlineData("undo")]
    [InlineData("redo")]
    [InlineData("save")]
    [InlineData("open")]
    [InlineData("new")]
    [InlineData("saveAs")]
    [InlineData("close")]
    public void HostKey_KnownActions(string action) =>
        Assert.Equal(new HostKeyMessage(action), WebMessageParser.Parse($$"""{"type":"hostKey","action":"{{action}}"}"""));

    [Theory]
    [InlineData("diff")]
    [InlineData("preview")]
    [InlineData("restartServer")]
    [InlineData("exit")]
    [InlineData("clearRecent")]
    public void HostCommand_KnownActions(string action) =>
        Assert.Equal(new HostCommandMessage(action, null, null), WebMessageParser.Parse($$"""{"type":"hostCommand","action":"{{action}}"}"""));

    [Fact]
    public void HostCommand_OpenRecentNeedsAPath()
    {
        Assert.Equal(new HostCommandMessage("openRecent", "C:\\a\\installo.yaml", null), WebMessageParser.Parse("""{"type":"hostCommand","action":"openRecent","path":"C:\\a\\installo.yaml"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"hostCommand","action":"openRecent"}"""));
    }

    [Fact]
    public void HostCommand_AutoSaveNeedsABoolean()
    {
        Assert.Equal(new HostCommandMessage("autoSave", null, true), WebMessageParser.Parse("""{"type":"hostCommand","action":"autoSave","value":true}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"hostCommand","action":"autoSave"}"""));
    }

    [Fact]
    public void HostCommand_UnknownActionIsRejected() => Assert.Null(WebMessageParser.Parse("""{"type":"hostCommand","action":"format"}"""));

    [Fact]
    public void HostKey_UnknownActionIsRejected() => Assert.Null(WebMessageParser.Parse("""{"type":"hostKey","action":"format"}"""));

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"type":5}""")]
    [InlineData("""{"type":"launchMissiles"}""")]
    [InlineData("{\"type\":\"ready\"")]
    public void GarbageIsRejected(string json) => Assert.Null(WebMessageParser.Parse(json));

    [Fact]
    public void OversizedMessageIsRejected() =>
        Assert.Null(WebMessageParser.Parse("{\"type\":\"log\",\"message\":\"" + new string('a', WebMessageParser.MaxMessageLength) + "\"}"));
}
