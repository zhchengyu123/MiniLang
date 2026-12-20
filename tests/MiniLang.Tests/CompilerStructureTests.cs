using MiniLang.Compiler.Semantics;
using Xunit;

namespace MiniLang.Tests;

public sealed class CompilerStructureTests
{
    [Fact]
    public void CompilerIntrinsics_AreUniqueAndGrouped()
    {
        IReadOnlyList<CompilerIntrinsicDescriptor> all =
            CompilerIntrinsics.All;

        Assert.Equal(18, all.Count);
        Assert.Equal(
            all.Count,
            all.Select(item => item.Name)
                .Distinct(StringComparer.Ordinal)
                .Count());
        Assert.Equal(
            all.Count,
            all.Select(item => item.Intrinsic)
                .Distinct()
                .Count());
        Assert.Equal(
            9,
            all.Count(item =>
                item.Domain == CompilerIntrinsicDomain.Array));
        Assert.Equal(
            7,
            all.Count(item =>
                item.Domain == CompilerIntrinsicDomain.Result));
        Assert.Equal(
            2,
            all.Count(item =>
                item.Domain == CompilerIntrinsicDomain.Exception));

        foreach (CompilerIntrinsicDescriptor item in all)
        {
            Assert.True(
                CompilerIntrinsics.TryGet(
                    item.Name,
                    out CompilerIntrinsicDescriptor found));
            Assert.Equal(item, found);
        }
    }

    [Fact]
    public void SemanticReservedNames_CoverBuiltinsAndCompilerIntrinsics()
    {
        Assert.True(SemanticReservedNames.IsReserved("print"));
        Assert.True(SemanticReservedNames.IsReserved("len"));
        Assert.True(SemanticReservedNames.IsReserved("ok"));
        Assert.True(SemanticReservedNames.IsReserved("panic"));
        Assert.False(SemanticReservedNames.IsReserved("customName"));
    }
}
