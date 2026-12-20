using System.Numerics;
using MiniLang.Numerics;
using Xunit;

namespace MiniLang.Tests;

public sealed class BigRealTests
{
    private static readonly RealContext Ctx = RealContext.Default;

    private static BigReal R(string text, RealContext? context = null)
    {
        return BigReal.Parse(text, context ?? Ctx);
    }

    private static string S(string text, RealContext? context = null)
    {
        return R(text, context).ToString();
    }

    [Fact]
    public void ToString_UsesSpecifiedCanonicalFormat()
    {
        Assert.Equal("0.0", S("0"));
        Assert.Equal("0.0", S("-0.0"));
        Assert.Equal("1.0", S("1"));
        Assert.Equal("-1.0", S("-1"));
        Assert.Equal("1.5", S("1.50"));
        Assert.Equal("123.45", S("123.4500"));
        Assert.Equal("1000.0", S("1000"));
        Assert.Equal("0.0001", S("1e-4"));
        Assert.Equal("1.0e-5", S("1e-5"));
        Assert.Equal("100000000000000.0", S("1e14"));
        Assert.Equal("1.0e+15", S("1e15"));
        Assert.Equal("1.23e+15", S("1.23e15"));
        Assert.Equal("NaN", S("NaN"));
        Assert.Equal("Infinity", S("Infinity"));
        Assert.Equal("-Infinity", S("-Infinity"));
    }

    [Fact]
    public void Parse_AcceptsIntegerFractionalAndScientificForms()
    {
        Assert.Equal("1.0", S("1."));
        Assert.Equal("0.5", S(".5"));
        Assert.Equal("1.5", S("+1.5"));
        Assert.Equal("-1.5", S("-1.5"));
        Assert.Equal("Infinity", S("+Infinity"));
        Assert.Equal("10000000000.0", S("10e9"));
        Assert.Equal("0.000123", S("0.000123"));
    }

    [Fact]
    public void Rounding_UsesHalfEven()
    {
        var context = new RealContext(3);

        Assert.Equal("1.23", S("1.2345", context));
        Assert.Equal("1.24", S("1.235", context));
        Assert.Equal("1.22", S("1.225", context));
        Assert.Equal("1.24", S("1.245", context));
        Assert.Equal("1000.0", S("999.5", context));
        Assert.Equal("0.00123", S("0.0012345", context));
    }

    [Fact]
    public void Add_RespectsPrecisionAndSpecialValues()
    {
        var context = new RealContext(3);

        Assert.Equal("1.24", BigReal.Add(R("1.23", context), R("0.005", context), context).ToString());
        Assert.Equal("1.23", BigReal.Add(R("1.23", context), R("0.004", context), context).ToString());
        Assert.Equal("4.6", BigReal.Add(R("1.2"), R("3.4"), Ctx).ToString());
        Assert.Equal("-2.2", BigReal.Subtract(R("1.2"), R("3.4"), Ctx).ToString());
        Assert.Equal("NaN", BigReal.Add(BigReal.NaN, BigReal.One, Ctx).ToString());
        Assert.Equal("NaN", BigReal.Add(BigReal.PositiveInfinity, BigReal.NegativeInfinity, Ctx).ToString());
        Assert.Equal("Infinity", BigReal.Add(BigReal.PositiveInfinity, BigReal.One, Ctx).ToString());
        Assert.Equal("1.0e+100", BigReal.Add(R("1e100"), BigReal.One, Ctx).ToString());
    }

    [Fact]
    public void Add_ThrowsWhenExponentAlignmentExceedsResourceLimit()
    {
        Assert.Throws<BigRealException>(
            () => BigReal.Add(R("1e1000001"), BigReal.One, Ctx));
    }

    [Fact]
    public void MultiplyAndDivide_WorkAndRound()
    {
        var ten = new RealContext(10);

        Assert.Equal("10.0", BigReal.Multiply(R("2.5"), R("4"), Ctx).ToString());
        Assert.Equal("2.5", BigReal.Divide(R("10"), R("4"), Ctx).ToString());
        Assert.Equal("0.3333333333", BigReal.Divide(R("1"), R("3"), ten).ToString());
        Assert.Equal("0.6666666667", BigReal.Divide(R("2"), R("3"), ten).ToString());
        Assert.Equal("-0.3333333333", BigReal.Divide(R("-1"), R("3"), ten).ToString());

        Assert.Equal("Infinity", BigReal.Divide(R("1"), R("0"), Ctx).ToString());
        Assert.Equal("-Infinity", BigReal.Divide(R("-1"), R("0"), Ctx).ToString());
        Assert.Equal("NaN", BigReal.Divide(R("0"), R("0"), Ctx).ToString());
        Assert.Equal("0.0", BigReal.Divide(R("1"), BigReal.PositiveInfinity, Ctx).ToString());
        Assert.Equal("NaN", BigReal.Multiply(BigReal.PositiveInfinity, BigReal.Zero, Ctx).ToString());
    }

    [Fact]
    public void FloorAndCeil_AreExactAndHandleSpecialValues()
    {
        Assert.Equal("2.0", R("2.7").Floor().ToString());
        Assert.Equal("-3.0", R("-2.3").Floor().ToString());
        Assert.Equal("3.0", R("2.1").Ceil().ToString());
        Assert.Equal("-2.0", R("-2.3").Ceil().ToString());
        Assert.Equal("2.0", R("2.0").Floor().ToString());
        Assert.Equal("2.0", R("2.0").Ceil().ToString());
        Assert.Equal("0.0", R("0.001").Floor().ToString());
        Assert.Equal("1.0", R("0.001").Ceil().ToString());
        Assert.Equal("-1.0", R("-0.001").Floor().ToString());
        Assert.Equal("0.0", R("-0.001").Ceil().ToString());
        Assert.Equal("0.0", R("1e-100").Floor().ToString());
        Assert.Equal("1.0", R("1e-100").Ceil().ToString());
        Assert.Equal("-1.0", R("-1e-100").Floor().ToString());
        Assert.Equal("0.0", R("-1e-100").Ceil().ToString());
        Assert.Equal("NaN", BigReal.NaN.Floor().ToString());
        Assert.Equal("Infinity", BigReal.PositiveInfinity.Ceil().ToString());
    }

    [Fact]
    public void ToBigInteger_TruncatesTowardZero()
    {
        Assert.Equal(new BigInteger(2), R("2.9").ToBigInteger());
        Assert.Equal(new BigInteger(-2), R("-2.9").ToBigInteger());
        Assert.Equal(BigInteger.Zero, R("0.9").ToBigInteger());
        Assert.Equal(BigInteger.Zero, R("-0.9").ToBigInteger());
        Assert.Equal(BigInteger.Pow(10, 30), R("1e30").ToBigInteger());

        Assert.Throws<BigRealException>(() => BigReal.NaN.ToBigInteger());
        Assert.Throws<BigRealException>(() => BigReal.PositiveInfinity.ToBigInteger());
    }

    [Fact]
    public void FromInteger_RoundsToContextPrecision()
    {
        var context = new RealContext(3);

        Assert.Equal("0.0", BigReal.FromInteger(BigInteger.Zero, context).ToString());
        Assert.Equal("12300.0", BigReal.FromInteger(new BigInteger(12345), context).ToString());
        Assert.Equal("12400.0", BigReal.FromInteger(new BigInteger(12350), context).ToString());
        Assert.Equal("12400.0", BigReal.FromInteger(new BigInteger(12450), context).ToString());
    }

    [Fact]
    public void Sqrt_ComputesAndHandlesSpecialValues()
    {
        var ten = new RealContext(10);

        Assert.Equal("1.414213562", BigReal.Sqrt(R("2"), ten).ToString());
        Assert.Equal("1.41", BigReal.Sqrt(R("2"), new RealContext(3)).ToString());
        Assert.Equal("3.0", BigReal.Sqrt(R("9"), Ctx).ToString());
        Assert.Equal("1.5", BigReal.Sqrt(R("2.25"), Ctx).ToString());
        Assert.Equal("0.0", BigReal.Sqrt(R("0"), Ctx).ToString());
        Assert.Equal("0.0001", BigReal.Sqrt(R("1e-8"), Ctx).ToString());
        Assert.Equal("1.0e+50", BigReal.Sqrt(R("1e100"), Ctx).ToString());

        Assert.Equal("NaN", BigReal.Sqrt(R("-1"), Ctx).ToString());
        Assert.Equal("NaN", BigReal.Sqrt(BigReal.NegativeInfinity, Ctx).ToString());
        Assert.Equal("Infinity", BigReal.Sqrt(BigReal.PositiveInfinity, Ctx).ToString());
        Assert.Equal("NaN", BigReal.Sqrt(BigReal.NaN, Ctx).ToString());
    }

    [Fact]
    public void Pow_HandlesIntegerExponentsAndSpecialValues()
    {
        Assert.Equal("8.0", BigReal.Pow(R("2"), new BigInteger(3), Ctx).ToString());
        Assert.Equal("0.125", BigReal.Pow(R("2"), new BigInteger(-3), Ctx).ToString());
        Assert.Equal("-8.0", BigReal.Pow(R("-2"), new BigInteger(3), Ctx).ToString());
        Assert.Equal("16.0", BigReal.Pow(R("-2"), new BigInteger(4), Ctx).ToString());
        Assert.Equal("1.0", BigReal.Pow(R("0"), BigInteger.Zero, Ctx).ToString());
        Assert.Equal("0.0", BigReal.Pow(R("0"), new BigInteger(2), Ctx).ToString());
        Assert.Equal("Infinity", BigReal.Pow(R("0"), new BigInteger(-1), Ctx).ToString());

        Assert.Equal("1.0", BigReal.Pow(BigReal.NaN, BigInteger.Zero, Ctx).ToString());
        Assert.Equal("NaN", BigReal.Pow(BigReal.NaN, new BigInteger(2), Ctx).ToString());
        Assert.Equal("Infinity", BigReal.Pow(BigReal.PositiveInfinity, new BigInteger(2), Ctx).ToString());
        Assert.Equal("0.0", BigReal.Pow(BigReal.PositiveInfinity, new BigInteger(-1), Ctx).ToString());
        Assert.Equal("-Infinity", BigReal.Pow(BigReal.NegativeInfinity, new BigInteger(3), Ctx).ToString());
        Assert.Equal("Infinity", BigReal.Pow(BigReal.NegativeInfinity, new BigInteger(2), Ctx).ToString());

        BigInteger evenHuge = BigInteger.Pow(10, 30);
        Assert.Equal("1.0", BigReal.Pow(R("-1"), evenHuge, Ctx).ToString());
        Assert.Equal("-1.0", BigReal.Pow(R("-1"), evenHuge + 1, Ctx).ToString());

        Assert.Throws<BigRealException>(
            () => BigReal.Pow(R("2"), new BigInteger(1000001), Ctx));
    }

    [Fact]
    public void ComparisonsFollowNaNandNumericRules()
    {
        Assert.True(BigReal.NumericEquals(R("1.0"), R("1.00")));
        Assert.False(BigReal.NumericEquals(BigReal.NaN, BigReal.NaN));
        Assert.Null(BigReal.CompareNumeric(BigReal.NaN, BigReal.One));
        Assert.True(BigReal.CompareNumeric(R("1.01"), R("1.0001")) > 0);
        Assert.True(BigReal.CompareNumeric(BigReal.NegativeInfinity, R("-1e100")) < 0);
        Assert.True(BigReal.CompareNumeric(R("1e-100"), BigReal.Zero) > 0);
        Assert.True(BigReal.CompareNumeric(R("-1e-100"), BigReal.Zero) < 0);
        Assert.Equal("NaN", BigReal.CompareNumeric(BigReal.NaN, BigReal.NaN) is null ? "NaN" : "wrong");
    }

    [Fact]
    public void StructuralEquality_IsNormalizedAndNaNIsEqualStructurally()
    {
        Assert.True(R("1.0").Equals(R("1.00")));
        Assert.Equal(R("1.0").GetHashCode(), R("1.00").GetHashCode());
        Assert.False(R("1.0").Equals(R("1.01")));
        Assert.True(BigReal.NaN.Equals(BigReal.NaN));
        Assert.False(BigReal.NumericEquals(R("1.0"), R("1.01")));
    }

    [Fact]
    public void NegateAndAbs_NormalizeSignsAndSpecialValues()
    {
        Assert.Equal("0.0", BigReal.Zero.Negate().ToString());
        Assert.Equal("-2.5", R("2.5").Negate().ToString());
        Assert.Equal("2.5", R("-2.5").Negate().ToString());
        Assert.Equal("2.5", R("-2.5").Abs().ToString());
        Assert.Equal("Infinity", BigReal.NegativeInfinity.Negate().ToString());
        Assert.Equal("Infinity", BigReal.NegativeInfinity.Abs().ToString());
        Assert.Equal("NaN", BigReal.NaN.Abs().ToString());
        Assert.Equal("NaN", BigReal.NaN.Negate().ToString());
    }

    [Fact]
    public void NegativeValues_AlsoUseHalfEvenRounding()
    {
        var context = new RealContext(3);

        Assert.Equal("-1.24", S("-1.235", context));
        Assert.Equal("-1.22", S("-1.225", context));
        Assert.Equal("-1.24", S("-1.245", context));
        Assert.Equal("-12300.0", BigReal.FromInteger(new BigInteger(-12345), context).ToString());
        Assert.Equal("-12400.0", BigReal.FromInteger(new BigInteger(-12350), context).ToString());
    }

    [Fact]
    public void FromFinite_NormalizesTrailingDecimalZeros()
    {
        BigReal value = BigReal.FromFinite(new BigInteger(2500), -2);

        Assert.Equal(new BigInteger(25), value.Coefficient);
        Assert.Equal(0, value.Exponent);
        Assert.Equal("25.0", value.ToString());
    }

    [Fact]
    public void Parse_RejectsInvalidInput()
    {
        Assert.Throws<FormatException>(() => R(""));
        Assert.Throws<FormatException>(() => R("abc"));
        Assert.Throws<FormatException>(() => R("1.2.3"));
        Assert.Throws<FormatException>(() => R("1e"));
        Assert.Throws<FormatException>(() => R("e10"));
        Assert.Throws<FormatException>(() => R("."));
        Assert.Throws<FormatException>(() => R("+"));
        Assert.Throws<FormatException>(() => R("1 2"));
        Assert.Throws<FormatException>(() => R("+NaN"));
        Assert.Throws<FormatException>(() => R("NaNx"));
        Assert.Throws<BigRealException>(() => R("1e1000000000000000000000000000000000000000000"));

        Assert.False(BigReal.TryParse("not-a-number", Ctx, out _));
        Assert.False(BigReal.TryParse("1e1000000000000000000000000000000000000000000", Ctx, out _));
        Assert.True(BigReal.TryParse("12.5", Ctx, out BigReal parsed));
        Assert.Equal("12.5", parsed.ToString());
    }

    [Fact]
    public void Context_RejectsNonPositivePrecision()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RealContext(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RealContext(-1));
        Assert.Equal(50, RealContext.Default.Precision);
    }
}
