using Installo.VisualStudio.Core;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    public class ProtocolTests
    {
        [Fact]
        public void ParsesReady()
        {
            Assert.Equal(WebMessageType.Ready, Protocol.Parse("{\"type\":\"ready\"}")!.Type);
        }

        [Fact]
        public void ParsesApplyEdits()
        {
            var m = Protocol.Parse("{\"type\":\"applyEdits\",\"version\":3,\"edits\":[{\"offset\":1,\"length\":2,\"text\":\"x\"}]}");
            Assert.NotNull(m);
            Assert.Equal(3, m!.Version);
            Assert.Single(m.Edits);
            Assert.Equal(1, m.Edits[0].Offset);
            Assert.Equal(2, m.Edits[0].Length);
            Assert.Equal("x", m.Edits[0].Text);
        }

        [Theory]
        [InlineData("{\"type\":\"applyEdits\",\"version\":\"3\",\"edits\":[]}")]
        [InlineData("{\"type\":\"applyEdits\",\"version\":3}")]
        [InlineData("{\"type\":\"applyEdits\",\"version\":3,\"edits\":[{\"offset\":1.5,\"length\":2,\"text\":\"x\"}]}")]
        [InlineData("{\"type\":\"applyEdits\",\"version\":3,\"edits\":[{\"offset\":1,\"length\":2}]}")]
        [InlineData("{\"type\":\"applyEdits\",\"version\":3,\"edits\":[5]}")]
        [InlineData("{\"type\":\"rpc\",\"method\":\"installo/model\"}")]
        [InlineData("{\"type\":\"rpc\",\"id\":{},\"method\":\"m\"}")]
        [InlineData("{\"type\":\"rpc\",\"id\":1,\"method\":5}")]
        [InlineData("{\"type\":\"openFile\"}")]
        [InlineData("{\"type\":\"pickFiles\",\"id\":1,\"kind\":\"disk\"}")]
        [InlineData("{\"type\":\"revealText\",\"offset\":\"3\"}")]
        [InlineData("{\"type\":\"log\"}")]
        [InlineData("{\"type\":\"nope\"}")]
        [InlineData("{\"type\":5}")]
        [InlineData("[1,2]")]
        [InlineData("not json")]
        [InlineData("")]
        [InlineData(null)]
        public void RejectsMalformedMessages(string? json)
        {
            Assert.Null(Protocol.Parse(json));
        }

        [Fact]
        public void OutOfRangeOffsetsAreClampedSoTheApplierRejectsThem()
        {
            var m = Protocol.Parse("{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":-5,\"length\":99999999999,\"text\":\"\"}]}");
            Assert.NotNull(m);
            Assert.Equal(-1, m!.Edits[0].Offset);
            Assert.Equal(int.MaxValue, m.Edits[0].Length);
        }

        [Fact]
        public void RpcKeepsTheIdTypeAndOptionalParams()
        {
            var n = Protocol.Parse("{\"type\":\"rpc\",\"id\":7,\"method\":\"installo/model\"}")!;
            Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Integer, n.Id!.Type);
            Assert.Null(n.Params);
            var s = Protocol.Parse("{\"type\":\"rpc\",\"id\":\"a-1\",\"method\":\"m\",\"params\":{\"x\":1}}")!;
            Assert.Equal(Newtonsoft.Json.Linq.JTokenType.String, s.Id!.Type);
            Assert.NotNull(s.Params);
        }

        [Fact]
        public void PickFilesDefaultsMultipleToFalse()
        {
            var m = Protocol.Parse("{\"type\":\"pickFiles\",\"id\":2,\"kind\":\"folder\"}")!;
            Assert.False(m.Multiple);
            Assert.Equal("folder", m.Kind);
            Assert.True(Protocol.Parse("{\"type\":\"pickFiles\",\"id\":2,\"kind\":\"file\",\"multiple\":true}")!.Multiple);
        }

        [Fact]
        public void LogDefaultsLevelToInfo()
        {
            var m = Protocol.Parse("{\"type\":\"log\",\"message\":\"hi\"}")!;
            Assert.Equal("info", m.Level);
            Assert.Equal("hi", m.Message);
        }

        [Fact]
        public void HugeMessagesAreRefused()
        {
            Assert.Null(Protocol.Parse("{\"type\":\"log\",\"message\":\"" + new string('a', Protocol.MaxMessageLength) + "\"}"));
        }

        [Theory]
        [InlineData("https://installo-studio.local/index.html", true)]
        [InlineData("https://installo-studio.local", true)]
        [InlineData("about:blank", true)]
        [InlineData("", true)]
        [InlineData("https://installo-studio.local.evil.com/", false)]
        [InlineData("https://evil.com/", false)]
        [InlineData("http://installo-studio.local/", false)]
        public void TrustedSources(string source, bool trusted)
        {
            Assert.Equal(trusted, Protocol.IsTrustedSource(source));
        }

        [Theory]
        [InlineData("{\"type\":\"hostKey\",\"key\":\"undo\"}", "undo")]
        [InlineData("{\"type\":\"hostKey\",\"key\":\"redo\"}", "redo")]
        [InlineData("{\"type\":\"hostKey\",\"key\":\"delete\"}", null)]
        [InlineData("{\"type\":\"ready\"}", null)]
        [InlineData("garbage", null)]
        public void HostKeyMessage(string json, string? expected)
        {
            Assert.Equal(expected, KeyRouting.ParseHostKey(json));
        }
    }
}


