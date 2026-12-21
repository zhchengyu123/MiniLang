using System.Numerics;
using MiniLang.Numerics;

namespace MiniLang.Core;

/// <summary>
/// 运行时的默认值规则。struct 的默认值需要字段布局，因此这里会抛出异常；
/// 调用方（编译器生成的代码）必须在拥有类型信息时把 struct 默认值展开为字段构造。
/// </summary>
public static class ValueDefaults
{
    public static Value Create(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        switch (type.Kind)
        {
            case TypeKind.Int:
                return Value.FromInt(BigInteger.Zero);

            case TypeKind.Real:
                return Value.FromReal(BigReal.Zero);

            case TypeKind.Bool:
                return Value.FromBool(false);

            case TypeKind.String:
                return Value.FromString(string.Empty);

            case TypeKind.I8:
            case TypeKind.I16:
            case TypeKind.I32:
            case TypeKind.I64:
            case TypeKind.I128:
            case TypeKind.U8:
            case TypeKind.U16:
            case TypeKind.U32:
            case TypeKind.U64:
            case TypeKind.U128:
                return Value.FromFixedInteger(type, BigInteger.Zero);

            case TypeKind.F32:
                return Value.FromF32(0.0f);

            case TypeKind.F64:
                return Value.FromF64(0.0);

            case TypeKind.Char:
                return Value.FromChar(0);

            case TypeKind.Type:
                return Value.FromType(TypeRef.Void);

            case TypeKind.Function:
                return Value.FromFunction(FunctionValue.Null(type));

            case TypeKind.Error:
                return Value.FromError(string.Empty);

            case TypeKind.Result:
                return Value.FromResult(ResultValue.ErrorOf(
                    type,
                    Value.FromError(string.Empty)));

            case TypeKind.PanicValue:
                return Value.FromPanic(PanicValue.NoPanic);

            case TypeKind.Class:
                return Value.FromNull(type);

            case TypeKind.Array:
                return Value.FromArray(
                    new ArrayValue(type, Create));

            case TypeKind.Struct:
                throw new InvalidOperationException(
                    "缺少 struct 字段布局，无法创建 " +
                    TypeRefInfo.ToKeyword(type) + " 的默认值。");

            default:
                throw new InvalidOperationException(
                    "类型不能作为默认值：" +
                    TypeRefInfo.ToKeyword(type) + "。");
        }
    }
}
