namespace MiniLang.Core;

/// <summary>
/// 模块与汇编使用的标识符规则。
///
/// 首字符为 Unicode 字母、下划线或 '$'；
/// 后续字符为 Unicode 字母、数字、下划线或 '$'。
/// 字符串区分大小写。
/// </summary>
public static class IdentifierRules
{
    /// <summary>判断名称是否为合法的模块/汇编标识符。</summary>
    public static bool IsValidIdentifier(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        char first = name[0];
        if (!(char.IsLetter(first) || first == '_' || first == '$'))
        {
            return false;
        }

        for (int index = 1; index < name.Length; index++)
        {
            char current = name[index];

            if (!(char.IsLetterOrDigit(current) ||
                  current == '_' ||
                  current == '$'))
            {
                return false;
            }
        }

        return true;
    }
}
