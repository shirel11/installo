using System.Collections.Generic;
using Installo.VisualStudio.Core;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    public class EditApplierTests
    {
        private static TextEditSpec E(int o, int l, string t) => new TextEditSpec(o, l, t);

        [Fact]
        public void AppliesEditsAgainstTheOriginalTextAsOneTransaction()
        {
            var b = new FakeBuffer("abcdef");
            var r = EditApplier.Apply(b, b.Version, new[] { E(4, 1, "XX"), E(0, 2, "-") });
            Assert.Equal(EditResult.Applied, r);
            Assert.Equal("-cdXXf", b.Text);
            Assert.Equal(1, b.Transactions);
        }

        [Fact]
        public void StaleVersionChangesNothing()
        {
            var b = new FakeBuffer("abc");
            Assert.Equal(EditResult.Stale, EditApplier.Apply(b, b.Version - 1, new[] { E(0, 1, "z") }));
            Assert.Equal("abc", b.Text);
            Assert.Equal(0, b.Transactions);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(0, -1)]
        [InlineData(2, 5)]
        [InlineData(4, 0)]
        [InlineData(int.MaxValue, int.MaxValue)]
        public void OutOfRangeEditsAreRejectedWholesale(int offset, int length)
        {
            var b = new FakeBuffer("abc");
            var r = EditApplier.Apply(b, b.Version, new[] { E(0, 1, "ok"), E(offset, length, "bad") });
            Assert.Equal(EditResult.InvalidRange, r);
            Assert.Equal("abc", b.Text);
        }

        [Fact]
        public void OverlappingEditsAreRejected()
        {
            var b = new FakeBuffer("abcdef");
            Assert.Equal(EditResult.InvalidRange, EditApplier.Apply(b, b.Version, new[] { E(0, 3, "x"), E(2, 2, "y") }));
            Assert.Equal("abcdef", b.Text);
        }

        [Fact]
        public void AdjacentAndInsertionEditsAreFine()
        {
            var b = new FakeBuffer("abcdef");
            Assert.Equal(EditResult.Applied, EditApplier.Apply(b, b.Version, new[] { E(0, 3, "x"), E(3, 0, "|"), E(3, 3, "y") }));
            Assert.Equal("x|y", b.Text);
        }

        [Fact]
        public void EditsAtTheEndOfTheTextAreValid()
        {
            var b = new FakeBuffer("abc");
            Assert.Equal(EditResult.Applied, EditApplier.Apply(b, b.Version, new[] { E(3, 0, "!") }));
            Assert.Equal("abc!", b.Text);
        }

        [Fact]
        public void ReadOnlyOrRefusingBuffersReject()
        {
            var ro = new FakeBuffer("abc") { IsReadOnly = true };
            Assert.Equal(EditResult.Rejected, EditApplier.Apply(ro, ro.Version, new[] { E(0, 1, "z") }));
            var refusing = new FakeBuffer("abc") { Refuse = true };
            Assert.Equal(EditResult.Rejected, EditApplier.Apply(refusing, refusing.Version, new[] { E(0, 1, "z") }));
            Assert.Equal("abc", refusing.Text);
        }

        [Fact]
        public void EmptyEditListIsANoOp()
        {
            var b = new FakeBuffer("abc");
            Assert.Equal(EditResult.Applied, EditApplier.Apply(b, b.Version, new List<TextEditSpec>()));
            Assert.Equal(0, b.Transactions);
        }

        [Fact]
        public void OffsetsAreUtf16CodeUnits()
        {
            // U+1F600 is a surrogate pair: two UTF-16 code units.
            var b = new FakeBuffer("a\U0001F600b");
            Assert.Equal(EditResult.Applied, EditApplier.Apply(b, b.Version, new[] { E(3, 1, "c") }));
            Assert.Equal("a\U0001F600c", b.Text);
        }
    }
}
