using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    /// <summary>Cancelling a request, the flush before a save, the picker filter and where a repository server may be found.</summary>
    public class CancelAndFlushTests
    {
        private sealed class Host : IStudioHostServices
        {
            public List<JObject> Posted { get; } = new List<JObject>();
            public IReadOnlyList<string>? Accept { get; private set; }
            public string Locale => "en";
            public void Post(JObject message) => Posted.Add(message);

            public async Task<JToken?> RequestAsync(string method, JToken parameters, CancellationToken cancellationToken)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return null;
            }

            public void Log(string line) { }
            public Task<bool> OpenPathAsync(string fullPath) => Task.FromResult(true);

            public Task<IReadOnlyList<string>> PickAsync(string kind, bool multiple, string baseFolder, IReadOnlyList<string> accept)
            {
                Accept = accept;
                return Task.FromResult<IReadOnlyList<string>>(new string[0]);
            }

            public void RevealText(int offset) { }
            public ThemeMessage CurrentTheme() => new ThemeMessage(ThemeKind.Dark, new Dictionary<string, string>());
            public JArray? KnownDiagnostics(string uri) => null;
        }

        [Fact]
        public async Task CancelRpcEndsTheRequestAsCancelled()
        {
            var h = new Host();
            var s = new StudioSession(new FakeBuffer("a: 1\n"), h);
            var rpc = s.HandleAsync("{\"type\":\"rpc\",\"id\":5,\"method\":\"installo/build\",\"params\":{}}");
            await s.HandleAsync("{\"type\":\"cancelRpc\",\"id\":99}"); // unknown: ignored
            Assert.False(rpc.IsCompleted);
            await s.HandleAsync("{\"type\":\"cancelRpc\",\"id\":5}");
            Assert.Same(rpc, await Task.WhenAny(rpc, Task.Delay(10000)));
            var answer = Assert.Single(h.Posted);
            Assert.Equal(5, (int)answer["id"]!);
            Assert.Equal(Protocol.RequestCancelled, (int)answer["error"]!["code"]!);
        }

        [Fact]
        public async Task FlushWaitsForTheAnswerWithItsId()
        {
            var h = new Host();
            var s = new StudioSession(new FakeBuffer("a: 1\n"), h);
            var flush = s.FlushAsync(TimeSpan.FromMinutes(1));
            var id = (int)Assert.Single(h.Posted)["id"]!;
            await s.HandleAsync("{\"type\":\"flushed\",\"id\":" + (id + 1) + "}");
            Assert.False(flush.IsCompleted);
            await s.HandleAsync("{\"type\":\"flushed\",\"id\":" + id + "}");
            Assert.Same(flush, await Task.WhenAny(flush, Task.Delay(10000)));
        }

        [Fact]
        public async Task FlushGivesUpOnASilentPage()
        {
            var flush = new StudioSession(new FakeBuffer("a: 1\n"), new Host()).FlushAsync(TimeSpan.FromMilliseconds(20));
            Assert.Same(flush, await Task.WhenAny(flush, Task.Delay(10000)));
        }

        [Fact]
        public async Task PickerGetsOnlyCleanExtensions()
        {
            var h = new Host();
            await new StudioSession(new FakeBuffer("a: 1\n"), h).HandleAsync("{\"type\":\"pickFiles\",\"id\":1,\"kind\":\"file\",\"accept\":[\"PNG\",\"ico\",\"*.exe\",\"a|b\",3]}");
            Assert.Equal(new[] { "png", "ico" }, h.Accept);
            Assert.Equal("*.png;*.ico|*.png;*.ico|All files (*.*)|*.*", Protocol.DialogFilter(h.Accept!));
            Assert.Equal(string.Empty, Protocol.DialogFilter(new string[0]));
        }

        [Theory]
        [InlineData(null, 0)]
        [InlineData("0", 0)]
        [InlineData("1", 1)]
        public void SolutionIsSearchedForAServerOnlyForDevelopers(string? developer, int count)
        {
            Assert.Equal(count, ServerResolver.RepoSearchRoots(new[] { @"C:\untrusted" }, developer).Count());
        }
    }
}
