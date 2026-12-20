namespace MiniLang.Core;

/// <summary>
/// TypeRef 的类型判断与文本名称映射。
/// </summary>
public static class TypeRefInfo
{
    /// <summary>判断枚举值是否为已定义的类型。</summary>
    public static bool IsValid(TypeRef type)
    {
        return type is TypeRef.Int
            or TypeRef.Real
            or TypeRef.Bool
            or TypeRef.String
            or TypeRef.Void;
    }

    /// <summary>判断类型是否可以作为值类型（int/real/bool/string）。</summary>
    public static bool IsValueType(TypeRef type)
    {
        return type is TypeRef.Int
            or TypeRef.Real
            or TypeRef.Bool
            or TypeRef.String;
    }

    /// <summary>返回源码和汇编中使用的类型关键字。</summary>
    public static string ToKeyword(TypeRef type)
    {
        return type switch
        {
            TypeRef.Int => "int",
            TypeRef.Real => "real",
            TypeRef.Bool => "bool",
            TypeRef.String => "string",
            TypeRef.Void => "void",
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                "未知的类型。")
        };
    }

    /// <summary>尝试解析类型关键字；区分大小写。</summary>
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

            default:
                type = default;
                return false;
        }
    }
}
