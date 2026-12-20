namespace MiniLang.Core;

/// <summary>
/// 源码中的位置。
/// Line、Column 从 1 开始，Offset 是源文本中从 0 开始的 UTF-16 码元偏移。
/// </summary>
public readonly record struct SourceLocation(
    string FilePath,
    int Line,
    int Column,
    int Offset)
{
    public override string ToString()
    {
        return string.IsNullOrEmpty(FilePath)
            ? Line + ":" + Column
            : FilePath + ":" + Line + ":" + Column;
    }
}
