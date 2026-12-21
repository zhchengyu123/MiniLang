using System.Numerics;

namespace MiniLang.Core;

/// <summary>
/// TypeRef 的类型判断、数组操作和文本名称映射。
/// </summary>
public static class TypeRefInfo
{
    /// <summary>Unicode 标量值的最大码点。</summary>
    public const int MaxUnicodeCodePoint = 0x10FFFF;

    /// <summary>判断类型是否为已定义的值类型或 void。</summary>
    public static bool IsValid(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.Kind == TypeKind.Function)
        {
            if (type.FunctionType is null ||
                type.ElementType is not null ||
                type.FixedLength is not null ||
                type.TypeParameterName is not null ||
                type.ResultTypeArgument is not null ||
                type.UserTypeName is not null)
            {
                return false;
            }

            foreach (TypeRef parameterType in
                     type.FunctionType.ParameterTypes)
            {
                if (!IsValueType(parameterType))
                {
                    return false;
                }
            }

            return IsValid(type.FunctionType.ReturnType);
        }

        if (type.Kind == TypeKind.Array)
        {
            if (type.ElementType is null ||
                type.TypeParameterName is not null ||
                type.ResultTypeArgument is not null ||
                type.UserTypeName is not null)
            {
                return false;
            }

            if (type.FixedLength is int length && length < 0)
            {
                return false;
            }

            return IsValueType(type.ElementType);
        }

        if (type.Kind == TypeKind.TypeParameter)
        {
            return !string.IsNullOrEmpty(type.TypeParameterName) &&
                   type.ElementType is null &&
                    type.FixedLength is null &&
                    type.ResultTypeArgument is null &&
                    type.FunctionType is null &&
                    type.UserTypeName is null;
        }

        if (type.Kind == TypeKind.Result)
        {
            return type.ResultTypeArgument is not null &&
                   IsValueType(type.ResultTypeArgument) &&
                   type.ElementType is null &&
                   type.FixedLength is null &&
                    type.FunctionType is null &&
                    type.TypeParameterName is null &&
                    type.UserTypeName is null;
        }

        if (type.Kind == TypeKind.UserTypeReference)
        {
            // 未解析的用户类型只存在于编译器语法树中；为保证数组、
            // Result 和函数类型语法可以携带它，这里按值类型接受。
            // 字节码序列化与模块校验会拒绝它。
            return IsValidUserTypeName(type.UserTypeName) &&
                   type.ElementType is null &&
                   type.FixedLength is null &&
                   type.FunctionType is null &&
                   type.TypeParameterName is null &&
                   type.ResultTypeArgument is null;
        }

        if (type.Kind == TypeKind.Struct ||
            type.Kind == TypeKind.Class)
        {
            return IsValidUserTypeName(type.UserTypeName) &&
                   type.ElementType is null &&
                   type.FixedLength is null &&
                   type.FunctionType is null &&
                   type.TypeParameterName is null &&
                   type.ResultTypeArgument is null;
        }

        if (type.Kind == TypeKind.Reference)
        {
            return type.ElementType is not null &&
                   IsUserStruct(type.ElementType) &&
                   IsValid(type.ElementType) &&
                   type.FixedLength is null &&
                   type.FunctionType is null &&
                   type.TypeParameterName is null &&
                   type.ResultTypeArgument is null &&
                   type.UserTypeName is null;
        }

        return type.ElementType is null &&
               type.FixedLength is null &&
               type.FunctionType is null &&
               type.TypeParameterName is null &&
               type.ResultTypeArgument is null &&
               type.UserTypeName is null;
    }

    /// <summary>判断类型是否可以作为值类型。</summary>
    public static bool IsValueType(TypeRef type)
    {
        return IsValid(type) && type.Kind != TypeKind.Void;
    }

    /// <summary>判断是否为数组类型。</summary>
    public static bool IsArray(TypeRef type)
    {
        return type.Kind == TypeKind.Array;
    }

    /// <summary>判断是否为函数类型。</summary>
    public static bool IsFunction(TypeRef type)
    {
        return type.Kind == TypeKind.Function;
    }

    /// <summary>判断是否为泛型类型参数。</summary>
    public static bool IsTypeParameter(TypeRef type)
    {
        return type.Kind == TypeKind.TypeParameter;
    }

    public static bool IsResult(TypeRef type)
    {
        return type.Kind == TypeKind.Result;
    }

    public static bool IsError(TypeRef type)
    {
        return type.Kind == TypeKind.Error;
    }

    public static bool IsPanicValue(TypeRef type)
    {
        return type.Kind == TypeKind.PanicValue;
    }

    /// <summary>判断是否为尚未解析的用户类型名。</summary>
    public static bool IsUserTypeReference(TypeRef type)
    {
        return type.Kind == TypeKind.UserTypeReference;
    }

    /// <summary>
    /// 判断类型内部是否仍包含未解析的用户类型名占位符。
    /// 编译器完成绑定后，所有这种占位符都必须被替换。
    /// </summary>
    public static bool ContainsUserTypeReference(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsUserTypeReference)
        {
            return true;
        }

        if (type.IsArray && type.ElementType is not null)
        {
            return ContainsUserTypeReference(type.ElementType);
        }

        if (type.IsReference && type.ElementType is not null)
        {
            return ContainsUserTypeReference(type.ElementType);
        }

        if (type.IsFunction && type.FunctionType is not null)
        {
            foreach (TypeRef parameterType in
                     type.FunctionType.ParameterTypes)
            {
                if (ContainsUserTypeReference(parameterType))
                {
                    return true;
                }
            }

            return ContainsUserTypeReference(type.FunctionType.ReturnType);
        }

        if (type.IsResult && type.ResultTypeArgument is not null)
        {
            return ContainsUserTypeReference(type.ResultTypeArgument);
        }

        return false;
    }

    /// <summary>判断是否为用户定义的 struct。</summary>
    public static bool IsUserStruct(TypeRef type)
    {
        return type.Kind == TypeKind.Struct;
    }

    /// <summary>判断是否为用户定义的 class。</summary>
    public static bool IsUserClass(TypeRef type)
    {
        return type.Kind == TypeKind.Class;
    }

    /// <summary>判断是否为用户定义的 struct 或 class。</summary>
    public static bool IsUserType(TypeRef type)
    {
        return IsUserStruct(type) || IsUserClass(type);
    }

    /// <summary>判断是否为内部引用类型。</summary>
    public static bool IsReference(TypeRef type)
    {
        return type.Kind == TypeKind.Reference;
    }

    /// <summary>取得引用类型的目标类型；不是引用抛出异常。</summary>
    public static TypeRef GetReferenceTarget(TypeRef type)
    {
        if (!type.IsReference || type.ElementType is null)
        {
            throw new ArgumentException(
                "类型不是引用类型。",
                nameof(type));
        }

        return type.ElementType;
    }

    /// <summary>
    /// 判断文本是否为合法的用户类型名：简单标识符，或
    /// 模块限定名 module.Type。用户类型名区分大小写。
    /// </summary>
    public static bool IsValidUserTypeName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        int separator = name.IndexOf('.', StringComparison.Ordinal);

        if (separator < 0)
        {
            return IdentifierRules.IsValidIdentifier(name);
        }

        if (name.IndexOf('.', separator + 1) >= 0)
        {
            return false;
        }

        return IdentifierRules.IsValidIdentifier(name[..separator]) &&
               IdentifierRules.IsValidIdentifier(name[(separator + 1)..]);
    }

    /// <summary>判断类型（包括数组/函数类型内部）是否含有类型参数。</summary>
    public static bool ContainsTypeParameter(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsTypeParameter)
        {
            return true;
        }

        if (type.IsArray && type.ElementType is not null)
        {
            return ContainsTypeParameter(type.ElementType);
        }

        if (type.IsFunction && type.FunctionType is not null)
        {
            foreach (TypeRef parameterType in
                     type.FunctionType.ParameterTypes)
            {
                if (ContainsTypeParameter(parameterType))
                {
                    return true;
                }
            }

            return ContainsTypeParameter(type.FunctionType.ReturnType);
        }

        if (type.IsResult &&
            type.ResultTypeArgument is not null)
        {
            return ContainsTypeParameter(type.ResultTypeArgument);
        }

        if (type.IsReference && type.ElementType is not null)
        {
            return ContainsTypeParameter(type.ElementType);
        }

        return false;
    }

    /// <summary>判断类型是否可作为 .mlbc 常量池中的值类型。</summary>
    public static bool IsConstantType(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return IsValid(type) &&
               IsValueType(type) &&
               !type.IsArray &&
               !type.IsFunction &&
               !type.IsTypeParameter &&
               !type.IsResult &&
               !type.IsError &&
               !type.IsPanicValue &&
               !type.IsUserType &&
               !type.IsReference &&
               !type.IsUserTypeReference;
    }

    /// <summary>取得数组元素类型；不是数组时抛出异常。</summary>
    public static TypeRef GetArrayElementType(TypeRef type)
    {
        if (type.Kind != TypeKind.Array ||
            type.ElementType is null)
        {
            throw new ArgumentException(
                "类型不是数组。",
                nameof(type));
        }

        return type.ElementType;
    }

    /// <summary>取得数组长度；可变长度数组返回 null，非数组抛出异常。</summary>
    public static int? GetArrayLength(TypeRef type)
    {
        if (type.Kind != TypeKind.Array)
        {
            throw new ArgumentException(
                "类型不是数组。",
                nameof(type));
        }

        return type.FixedLength;
    }

    /// <summary>判断是否为固定宽度整数类型。</summary>
    public static bool IsFixedInteger(TypeRef type)
    {
        return type.Kind is TypeKind.I8
            or TypeKind.I16
            or TypeKind.I32
            or TypeKind.I64
            or TypeKind.I128
            or TypeKind.U8
            or TypeKind.U16
            or TypeKind.U32
            or TypeKind.U64
            or TypeKind.U128;
    }

    /// <summary>判断是否为整数类型（int 或固定宽度整数）。</summary>
    public static bool IsInteger(TypeRef type)
    {
        return type.Kind == TypeKind.Int || IsFixedInteger(type);
    }

    /// <summary>判断是否为无符号整数类型。</summary>
    public static bool IsUnsignedInteger(TypeRef type)
    {
        return type.Kind is TypeKind.U8
            or TypeKind.U16
            or TypeKind.U32
            or TypeKind.U64
            or TypeKind.U128;
    }

    /// <summary>判断是否为有符号整数类型。</summary>
    public static bool IsSignedInteger(TypeRef type)
    {
        return type.Kind == TypeKind.Int ||
               (IsFixedInteger(type) && !IsUnsignedInteger(type));
    }

    /// <summary>判断是否为浮点类型。</summary>
    public static bool IsFloat(TypeRef type)
    {
        return type.Kind is TypeKind.Real
            or TypeKind.F32
            or TypeKind.F64;
    }

    /// <summary>判断是否为数值类型。</summary>
    public static bool IsNumeric(TypeRef type)
    {
        return IsInteger(type) || IsFloat(type);
    }

    /// <summary>判断是否为允许显式转换的目标类型。</summary>
    public static bool IsCastTarget(TypeRef type)
    {
        return IsNumeric(type) ||
               type.Kind == TypeKind.Char ||
               type.IsError;
    }

    /// <summary>
    /// 判断是否允许显式转换。数值类型之间可以互相转换；
    /// char 只与整数类型互相转换；数组不参与显式转换。
    /// </summary>
    public static bool CanExplicitConvert(TypeRef from, TypeRef to)
    {
        if (from.IsArray || to.IsArray ||
            from.IsFunction || to.IsFunction ||
            from.IsTypeParameter || to.IsTypeParameter ||
            from.IsResult || to.IsResult ||
            from.IsUserType || to.IsUserType ||
            from.IsUserTypeReference || to.IsUserTypeReference ||
            from.IsReference || to.IsReference)
        {
            return false;
        }

        if (from == to)
        {
            return IsCastTarget(from);
        }

        if (from == TypeRef.String && to.IsError)
        {
            return true;
        }

        if (IsNumeric(from) && IsNumeric(to))
        {
            return true;
        }

        return (from.Kind == TypeKind.Char && IsInteger(to)) ||
               (to.Kind == TypeKind.Char && IsInteger(from));
    }

    /// <summary>
    /// 取得固定宽度整数的范围。
    /// int 是任意精度整数，不在此范围内，返回 false。
    /// </summary>
    public static bool TryGetFixedIntegerRange(
        TypeRef type,
        out BigInteger min,
        out BigInteger max)
    {
        if (!IsFixedInteger(type))
        {
            min = BigInteger.Zero;
            max = BigInteger.Zero;
            return false;
        }

        int bits = GetFixedIntegerBits(type);
        BigInteger limit = BigInteger.One << bits;

        if (IsUnsignedInteger(type))
        {
            min = BigInteger.Zero;
            max = limit - BigInteger.One;
        }
        else
        {
            BigInteger signedLimit = BigInteger.One << (bits - 1);
            min = -signedLimit;
            max = signedLimit - BigInteger.One;
        }

        return true;
    }

    /// <summary>取得固定宽度整数的位宽；非固定宽度整数抛出异常。</summary>
    public static int GetFixedIntegerBits(TypeRef type)
    {
        return type.Kind switch
        {
            TypeKind.I8 or TypeKind.U8 => 8,
            TypeKind.I16 or TypeKind.U16 => 16,
            TypeKind.I32 or TypeKind.U32 => 32,
            TypeKind.I64 or TypeKind.U64 => 64,
            TypeKind.I128 or TypeKind.U128 => 128,
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "不是固定宽度整数类型。")
        };
    }

    /// <summary>判断一个值是否为合法的 Unicode 标量值。</summary>
    public static bool IsValidUnicodeScalar(int codePoint)
    {
        return codePoint >= 0 &&
               codePoint <= MaxUnicodeCodePoint &&
               !(codePoint >= 0xD800 && codePoint <= 0xDFFF);
    }

    /// <summary>返回源码和汇编中使用的类型关键字或数组类型语法。</summary>
    public static string ToKeyword(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.Kind == TypeKind.Array)
        {
            TypeRef elementType = GetArrayElementType(type);
            string element = ToKeyword(elementType);

            if (elementType.IsFunction)
            {
                element = "(" + element + ")";
            }

            if (type.FixedLength is int length)
            {
                return "[" + element + "; " + length + "]";
            }

            return element + "[]";
        }

        if (type.Kind == TypeKind.Function)
        {
            if (type.FunctionType is not FunctionTypeInfo functionType)
            {
                throw new ArgumentException(
                    "函数类型缺少函数签名。",
                    nameof(type));
            }

            return "fn(" +
                string.Join(
                    ", ",
                    functionType.ParameterTypes.Select(ToKeyword)) +
                ") -> " +
                ToKeyword(functionType.ReturnType);
        }

        if (type.Kind == TypeKind.TypeParameter)
        {
            return type.TypeParameterName ??
                throw new ArgumentException(
                    "类型参数缺少名称。",
                    nameof(type));
        }

        if (type.Kind == TypeKind.Result)
        {
            TypeRef? argument = type.ResultTypeArgument;

            if (argument is null)
            {
                throw new ArgumentException(
                    "Result 类型缺少类型实参。",
                    nameof(type));
            }

            return "Result<" + ToKeyword(argument) + ">";
        }

        if (type.Kind == TypeKind.Error)
        {
            return "error";
        }

        if (type.Kind == TypeKind.PanicValue)
        {
            return "panicValue";
        }

        if (type.Kind == TypeKind.UserTypeReference ||
            type.Kind == TypeKind.Struct ||
            type.Kind == TypeKind.Class)
        {
            return type.UserTypeName ??
                throw new ArgumentException(
                    "用户类型缺少名称。",
                    nameof(type));
        }

        if (type.Kind == TypeKind.Reference)
        {
            if (type.ElementType is null)
            {
                throw new ArgumentException(
                    "引用类型缺少目标类型。",
                    nameof(type));
            }

            return "&" + ToKeyword(type.ElementType);
        }

        return type.Kind switch
        {
            TypeKind.Int => "int",
            TypeKind.Real => "real",
            TypeKind.Bool => "bool",
            TypeKind.String => "string",
            TypeKind.Void => "void",
            TypeKind.I8 => "i8",
            TypeKind.I16 => "i16",
            TypeKind.I32 => "i32",
            TypeKind.I64 => "i64",
            TypeKind.I128 => "i128",
            TypeKind.U8 => "u8",
            TypeKind.U16 => "u16",
            TypeKind.U32 => "u32",
            TypeKind.U64 => "u64",
            TypeKind.U128 => "u128",
            TypeKind.F32 => "f32",
            TypeKind.F64 => "f64",
            TypeKind.Char => "char",
            TypeKind.Type => "type",
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "未知的类型。")
        };
    }

    /// <summary>尝试解析标量类型关键字；区分大小写。</summary>
    public static bool TryParseKeyword(string? text, out TypeRef type)
    {
        switch (text)
        {
            case "int":
                type = TypeRef.Int;
                return true;

            case "real":
                type = TypeRef.Real;
                return true;

            case "bool":
                type = TypeRef.Bool;
                return true;

            case "string":
                type = TypeRef.String;
                return true;

            case "void":
                type = TypeRef.Void;
                return true;

            case "i8":
                type = TypeRef.I8;
                return true;

            case "i16":
                type = TypeRef.I16;
                return true;

            case "i32":
                type = TypeRef.I32;
                return true;

            case "i64":
                type = TypeRef.I64;
                return true;

            case "i128":
                type = TypeRef.I128;
                return true;

            case "u8":
                type = TypeRef.U8;
                return true;

            case "u16":
                type = TypeRef.U16;
                return true;

            case "u32":
                type = TypeRef.U32;
                return true;

            case "u64":
                type = TypeRef.U64;
                return true;

            case "u128":
                type = TypeRef.U128;
                return true;

            case "f32":
                type = TypeRef.F32;
                return true;

            case "f64":
                type = TypeRef.F64;
                return true;

            case "char":
                type = TypeRef.Char;
                return true;

            case "type":
                type = TypeRef.Type;
                return true;

            case "error":
                type = TypeRef.Error;
                return true;

            case "panicValue":
                type = TypeRef.PanicValue;
                return true;

            default:
                type = null!;
                return false;
        }
    }

    /// <summary>取得标量类型的数值编码；数组不能作为标量编码。</summary>
    public static int GetScalarCode(TypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsArray || type.IsFunction ||
            type.IsTypeParameter || type.IsResult ||
            type.IsUserType || type.IsUserTypeReference ||
            type.IsReference)
        {
            throw new ArgumentException(
                "数组、Result、用户类型、内部引用和泛型类型参数没有标量编码。",
                nameof(type));
        }

        return (int)type.Kind;
    }

    /// <summary>尝试按标量类型编码取得类型。</summary>
    public static bool TryGetScalarType(int code, out TypeRef type)
    {
        type = code switch
        {
            0 => TypeRef.Int,
            1 => TypeRef.Real,
            2 => TypeRef.Bool,
            3 => TypeRef.String,
            4 => TypeRef.Void,
            5 => TypeRef.I8,
            6 => TypeRef.I16,
            7 => TypeRef.I32,
            8 => TypeRef.I64,
            9 => TypeRef.I128,
            10 => TypeRef.U8,
            11 => TypeRef.U16,
            12 => TypeRef.U32,
            13 => TypeRef.U64,
            14 => TypeRef.U128,
            15 => TypeRef.F32,
            16 => TypeRef.F64,
            17 => TypeRef.Char,
            20 => TypeRef.Type,
            23 => TypeRef.Error,
            25 => TypeRef.PanicValue,
            _ => null!
        };

        return type is not null;
    }
}
