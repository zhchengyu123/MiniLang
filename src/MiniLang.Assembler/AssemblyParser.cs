using System.Globalization;
using System.IO;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Assembler;

/// <summary>
/// .mlasm 汇编器的第一遍解析和第二遍符号解析/编码。
///
/// 第一遍读取全部行，建立常量、全局、函数、标签和局部变量表；
/// 第二遍把符号引用解析为索引并构造 BytecodeModule。
/// </summary>
internal sealed partial class AssemblyParser
{
    private readonly string _filePath;
    private readonly List<AssemblySourceLine> _lines;
    private readonly List<AssemblyFileEntry> _fileEntries = new();
    private readonly List<string> _files = new();
    private readonly List<AssemblyConstant> _constants = new();
    private readonly Dictionary<string, int> _constantIndexes =
        new(StringComparer.Ordinal);
    private readonly List<AssemblyGlobal> _globals = new();
    private readonly Dictionary<string, int> _globalIndexes =
        new(StringComparer.Ordinal);
    private readonly List<AssemblyFunction> _functions = new();
    private readonly Dictionary<string, int> _functionIndexes =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeRef> _declaredTypes =
        new(StringComparer.Ordinal);

    private int _precision = RealContext.DefaultPrecision;
    private bool _hasPrecision;
    private bool _hasEntry;
    private string _entryName = string.Empty;
    private int _entryLine = 1;
    private int _entryColumn = 1;
    private bool _headerFinalized;
    private bool _functionsStarted;
    private bool _inFunction;
    private AssemblyFunction? _currentFunction;

    public AssemblyParser(string source, string filePath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filePath);

        _filePath = filePath;

        if (source.Length > 0 && source[0] == '\uFEFF')
        {
            source = source.Substring(1);
        }

        var lines = new List<AssemblySourceLine>();

        using (var reader = new StringReader(source))
        {
            string? text;
            int lineNumber = 0;

            while ((text = reader.ReadLine()) is not null)
            {
                lineNumber++;
                IReadOnlyList<AssemblyToken> tokens =
                    AssemblyLineTokenizer.Tokenize(
                        text,
                        _filePath,
                        lineNumber);
                lines.Add(new AssemblySourceLine(lineNumber, tokens));
            }
        }

        _lines = lines;
    }

    public BytecodeModule Parse()
    {
        foreach (AssemblySourceLine line in _lines)
        {
            if (line.Tokens.Count == 1)
            {
                continue;
            }

            if (_inFunction)
            {
                ParseFunctionLine(line);
            }
            else
            {
                ParseTopLevelLine(line);
            }
        }

        int eofLine = _lines.Count + 1;

        if (_inFunction)
        {
            throw Error(
                eofLine,
                1,
                "函数缺少 .endfunc。");
        }

        FinalizeHeader(eofLine, 1);
        int entryFunctionId = ResolveEntryFunction();
        return BuildModule(entryFunctionId);
    }

    private void ParseTopLevelLine(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        AssemblyToken first = tokens[0];

        if (first.Kind == AssemblyTokenKind.Directive)
        {
            switch (first.Text)
            {
                case ".precision":
                    ParsePrecision(line);
                    return;

                case ".entry":
                    ParseEntry(line);
                    return;

                case ".file":
                    ParseFile(line);
                    return;

                case ".type":
                    ParseTypeDeclaration(line);
                    return;

                case ".const":
                    EnsureHeaderReady(line, allowAfterFunctions: false);
                    ParseConstant(line);
                    return;

                case ".global":
                    EnsureHeaderReady(line, allowAfterFunctions: false);
                    ParseGlobal(line);
                    return;

                case ".func":
                    EnsureHeaderReady(line, allowAfterFunctions: true);
                    ParseFunctionHeader(line);
                    return;

                case ".local":
                case ".loc":
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        first.Text + " 只能出现在函数内。");

                case ".endfunc":
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        ".endfunc 没有对应的 .func。");

                default:
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        "未知的伪指令 '" + first.Text + "'。");
            }
        }

        if (first.Kind == AssemblyTokenKind.Identifier)
        {
            throw Error(
                line.LineNumber,
                first.Column,
                "指令和标签只能出现在函数内。");
        }

        throw Error(
            line.LineNumber,
            first.Column,
            "此处需要伪指令、标签或指令。");
    }

    private void EnsureHeaderReady(
        AssemblySourceLine line,
        bool allowAfterFunctions)
    {
        AssemblyToken first = line.Tokens[0];

        if (_functionsStarted && !allowAfterFunctions)
        {
            throw Error(
                line.LineNumber,
                first.Column,
                first.Text + " 必须位于第一个 .func 之前。");
        }

        FinalizeHeader(line.LineNumber, first.Column);
    }

    private void ParsePrecision(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        AssemblyToken directive = tokens[0];

        if (_hasPrecision)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                "重复的 .precision。");
        }

        if (_hasEntry || _headerFinalized)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                ".precision 必须位于 .entry 之前。");
        }

        int index = 1;
        AssemblyToken valueToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            line.LineNumber,
            ".precision 需要一个正整数。");
        int precision = ParsePositiveInt(
            valueToken,
            line.LineNumber,
            ".precision 需要一个正整数。");
        EnsureEndOfLine(tokens, index, line.LineNumber);

        _precision = precision;
        _hasPrecision = true;
    }

    private void ParseEntry(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        AssemblyToken directive = tokens[0];

        if (_hasEntry)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                "重复的 .entry。");
        }

        if (_headerFinalized)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                ".entry 必须位于 .const/.global/.func 之前。");
        }

        int index = 1;
        AssemblyToken nameToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            line.LineNumber,
            ".entry 需要函数名。");
        EnsureEndOfLine(tokens, index, line.LineNumber);

        _hasEntry = true;
        _entryName = nameToken.Text;
        _entryLine = line.LineNumber;
        _entryColumn = nameToken.Column;
    }

    private void ParseFile(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        AssemblyToken directive = tokens[0];

        if (!_hasEntry)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                ".file 必须位于 .entry 之后。");
        }

        if (_headerFinalized)
        {
            throw Error(
                line.LineNumber,
                directive.Column,
                ".file 必须位于 .const/.global/.func 之前。");
        }

        int index = 1;
        AssemblyToken idToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            line.LineNumber,
            ".file 需要文件 ID。");
        int fileId = ParseNonNegativeInt(
            idToken,
            line.LineNumber,
            ".file 的文件 ID 必须是非负整数。");
        AssemblyToken pathToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.String,
            line.LineNumber,
            ".file 需要双引号包围的文件路径。");
        EnsureEndOfLine(tokens, index, line.LineNumber);

        _fileEntries.Add(new AssemblyFileEntry(
            fileId,
            pathToken.StringValue ?? string.Empty,
            line.LineNumber,
            directive.Column));
    }

    private void ParseTypeDeclaration(AssemblySourceLine line)
    {
        if (_functionsStarted)
        {
            throw Error(
                line.LineNumber,
                line.Tokens[0].Column,
                ".type 必须位于第一个 .func 之前。");
        }

        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        int index = 1;
        string name = ParseQualifiedName(
            tokens,
            ref index,
            lineNumber,
            ".type 需要类型名。");

        if (!TypeRefInfo.IsValidUserTypeName(name))
        {
            throw Error(
                lineNumber,
                TokenAt(tokens, index - 1).Column,
                "用户类型名 '" + name + "' 无效。");
        }

        AssemblyToken kindToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".type 需要 struct 或 class。");
        TypeRef type;

        if (kindToken.Text == "struct")
        {
            type = TypeRef.StructOf(name);
        }
        else if (kindToken.Text == "class")
        {
            type = TypeRef.ClassOf(name);
        }
        else
        {
            throw Error(
                lineNumber,
                kindToken.Column,
                ".type 需要 struct 或 class。");
        }

        EnsureEndOfLine(tokens, index, lineNumber);

        if (_declaredTypes.ContainsKey(name))
        {
            throw Error(
                lineNumber,
                tokens[1].Column,
                "类型 '" + name + "' 重复声明。");
        }

        _declaredTypes.Add(name, type);
    }

    private string ParseQualifiedName(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        string message)
    {
        AssemblyToken first = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            message);
        string name = first.Text;

        if (TokenAt(tokens, index).Kind == AssemblyTokenKind.Dot)
        {
            index++;
            AssemblyToken second = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Identifier,
                lineNumber,
                "'.' 后需要类型名。");
            name += "." + second.Text;
        }

        if (TokenAt(tokens, index).Kind == AssemblyTokenKind.Dot)
        {
            throw Error(
                lineNumber,
                TokenAt(tokens, index).Column,
                "类型名最多只能包含一个模块限定。");
        }

        return name;
    }

    private void FinalizeHeader(int line, int column)
    {
        if (_headerFinalized)
        {
            return;
        }

        if (!_hasEntry)
        {
            throw Error(
                line,
                column,
                "缺少必需的 .entry 指令。");
        }

        int fileCount = _fileEntries.Count;
        var paths = new string[fileCount];
        var used = new bool[fileCount];

        foreach (AssemblyFileEntry entry in _fileEntries)
        {
            if (entry.Id < 0 || entry.Id >= fileCount)
            {
                throw Error(
                    entry.Line,
                    entry.Column,
                    "调试文件 ID 必须连续地位于 0.." +
                    (fileCount - 1) + "。");
            }

            if (used[entry.Id])
            {
                throw Error(
                    entry.Line,
                    entry.Column,
                    "调试文件 ID " + entry.Id + " 重复。");
            }

            used[entry.Id] = true;
            paths[entry.Id] = entry.Path;
        }

        _files.Clear();
        _files.AddRange(paths);
        _headerFinalized = true;
    }

    private void ParseFunctionLine(AssemblySourceLine line)
    {
        AssemblyFunction function = _currentFunction!;
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        AssemblyToken first = tokens[0];

        if (first.Kind == AssemblyTokenKind.Directive)
        {
            switch (first.Text)
            {
                case ".local":
                    ParseLocal(line, function);
                    return;

                case ".loc":
                    ParseLocation(line, function);
                    return;

                case ".endfunc":
                    ParseEndFunction(line, function);
                    return;

                case ".func":
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        "函数不能嵌套。");

                case ".precision":
                case ".entry":
                case ".file":
                case ".const":
                case ".global":
                case ".type":
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        first.Text + " 只能出现在函数外。");

                default:
                    throw Error(
                        line.LineNumber,
                        first.Column,
                        "未知的伪指令 '" + first.Text + "'。");
            }
        }

        if (first.Kind == AssemblyTokenKind.Identifier)
        {
            if (TokenAt(tokens, 1).Kind == AssemblyTokenKind.Colon)
            {
                ParseLabel(line, function);
                return;
            }

            ParseInstruction(line, function);
            return;
        }

        throw Error(
            line.LineNumber,
            first.Column,
            "此处需要标签或指令。");
    }

    private void ParseFunctionHeader(AssemblySourceLine line)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        int index = 1;
        AssemblyToken nameToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".func 需要函数名。");

        if (_functionIndexes.ContainsKey(nameToken.Text))
        {
            throw Error(
                lineNumber,
                nameToken.Column,
                "函数名 '" + nameToken.Text + "' 重复。");
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.LeftParen,
            lineNumber,
            ".func 函数名后需要 '('。");

        var parameters = new List<AssemblyParameter>();
        var parameterNames = new HashSet<string>(
            StringComparer.Ordinal);

        if (TokenAt(tokens, index).Kind ==
            AssemblyTokenKind.RightParen)
        {
            index++;
        }
        else
        {
            while (true)
            {
                AssemblyToken parameterName = Expect(
                    tokens,
                    ref index,
                    AssemblyTokenKind.Identifier,
                    lineNumber,
                    "参数需要名称。");

                if (!parameterNames.Add(parameterName.Text))
                {
                    throw Error(
                        lineNumber,
                        parameterName.Column,
                        "参数名 '" + parameterName.Text + "' 重复。");
                }

                Expect(
                    tokens,
                    ref index,
                    AssemblyTokenKind.Colon,
                    lineNumber,
                    "参数名后需要 ':'。");
                TypeRef parameterType = ParseType(
                    tokens,
                    ref index,
                    lineNumber,
                    allowVoid: false,
                    "参数",
                    "参数需要类型。");
                parameters.Add(new AssemblyParameter(
                    parameterName.Text,
                    parameterType));

                AssemblyTokenKind separator =
                    TokenAt(tokens, index).Kind;

                if (separator == AssemblyTokenKind.Comma)
                {
                    index++;
                    continue;
                }

                if (separator == AssemblyTokenKind.RightParen)
                {
                    index++;
                    break;
                }

                throw Error(
                    lineNumber,
                    TokenAt(tokens, index).Column,
                    "参数之间需要 ','，或以 ')' 结束参数列表。");
            }
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Arrow,
            lineNumber,
            ".func 的参数列表后需要 '->'。");
        TypeRef returnType = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: true,
            "返回",
            "需要返回类型。");
        EnsureEndOfLine(tokens, index, lineNumber);

        var function = new AssemblyFunction(
            nameToken.Text,
            lineNumber,
            nameToken.Column,
            returnType);

        for (int parameterIndex = 0;
             parameterIndex < parameters.Count;
             parameterIndex++)
        {
            AssemblyParameter parameter = parameters[parameterIndex];
            function.Parameters.Add(parameter);
            function.SlotIndexes.Add(parameter.Name, parameterIndex);
        }

        int functionId = _functions.Count;
        _functions.Add(function);
        _functionIndexes.Add(function.Name, functionId);
        _functionsStarted = true;
        _inFunction = true;
        _currentFunction = function;
    }

    private void ParseLocal(
        AssemblySourceLine line,
        AssemblyFunction function)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        AssemblyToken directive = tokens[0];

        if (function.BodyStarted)
        {
            throw Error(
                lineNumber,
                directive.Column,
                ".local 必须位于标签、.loc 和指令之前。");
        }

        int index = 1;
        AssemblyToken nameToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Identifier,
            lineNumber,
            ".local 需要局部变量名。");

        if (function.SlotIndexes.ContainsKey(nameToken.Text))
        {
            throw Error(
                lineNumber,
                nameToken.Column,
                "局部变量或参数名 '" + nameToken.Text +
                "' 在函数内重复。");
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Colon,
            lineNumber,
            "局部变量名后需要 ':'。");
        TypeRef type = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: false,
            "局部变量",
            "局部变量需要类型。");
        EnsureEndOfLine(tokens, index, lineNumber);

        int slotIndex =
            function.Parameters.Count + function.Locals.Count;
        function.Locals.Add(new AssemblyLocal(
            nameToken.Text,
            type));
        function.SlotIndexes.Add(nameToken.Text, slotIndex);
    }

    private void ParseLocation(
        AssemblySourceLine line,
        AssemblyFunction function)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        AssemblyToken directive = tokens[0];

        if (_files.Count == 0)
        {
            throw Error(
                lineNumber,
                directive.Column,
                ".loc 需要先用 .file 声明调试文件。");
        }

        if (function.PendingLocation is not null)
        {
            throw Error(
                lineNumber,
                directive.Column,
                "下一条指令最多只能有一个 .loc。");
        }

        int index = 1;
        AssemblyToken fileToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            lineNumber,
            ".loc 需要四个整数操作数。");
        int fileId = ParseNonNegativeInt(
            fileToken,
            lineNumber,
            ".loc 的文件 ID 必须是非负整数。");

        AssemblyToken sourceLineToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            lineNumber,
            ".loc 需要四个整数操作数。");
        int sourceLine = ParseNonNegativeInt(
            sourceLineToken,
            lineNumber,
            ".loc 的行号必须是从 1 开始的整数。");

        AssemblyToken sourceColumnToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            lineNumber,
            ".loc 需要四个整数操作数。");
        int sourceColumn = ParseNonNegativeInt(
            sourceColumnToken,
            lineNumber,
            ".loc 的列号必须是从 1 开始的整数。");

        AssemblyToken offsetToken = Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Number,
            lineNumber,
            ".loc 需要四个整数操作数。");
        int offset = ParseNonNegativeInt(
            offsetToken,
            lineNumber,
            ".loc 的偏移量必须是非负整数。");
        EnsureEndOfLine(tokens, index, lineNumber);

        if (fileId >= _files.Count)
        {
            throw Error(
                lineNumber,
                fileToken.Column,
                "文件 ID " + fileId + " 超出 .file 文件表范围。");
        }

        if (sourceLine == 0)
        {
            throw Error(
                lineNumber,
                sourceLineToken.Column,
                ".loc 的行号必须从 1 开始。");
        }

        if (sourceColumn == 0)
        {
            throw Error(
                lineNumber,
                sourceColumnToken.Column,
                ".loc 的列号必须从 1 开始。");
        }

        function.PendingLocation = new AssemblyPendingLocation(
            fileId,
            sourceLine,
            sourceColumn,
            offset,
            lineNumber,
            directive.Column);
        function.BodyStarted = true;
    }

    private void ParseLabel(
        AssemblySourceLine line,
        AssemblyFunction function)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        AssemblyToken nameToken = tokens[0];
        int index = 1;

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Colon,
            lineNumber,
            "标签名后需要 ':'。");
        EnsureEndOfLine(tokens, index, lineNumber);

        if (function.Labels.ContainsKey(nameToken.Text))
        {
            throw Error(
                lineNumber,
                nameToken.Column,
                "标签 '" + nameToken.Text + "' 重复。");
        }

        function.Labels.Add(
            nameToken.Text,
            new AssemblyLabel(
                function.Instructions.Count,
                lineNumber,
                nameToken.Column));
        function.BodyStarted = true;
    }

    private void ParseInstruction(
        AssemblySourceLine line,
        AssemblyFunction function)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        AssemblyToken mnemonicToken = tokens[0];

        if (!OpCodeInfo.TryParseMnemonic(
                mnemonicToken.Text,
                out OpCode code))
        {
            throw Error(
                lineNumber,
                mnemonicToken.Column,
                "未知的指令 '" + mnemonicToken.Text + "'。");
        }

        OpCodeDefinition definition =
            OpCodeInfo.GetDefinition(code);
        AssemblyInstruction instruction;

        if (code == OpCode.LoadOuter ||
            code == OpCode.StoreOuter ||
            code == OpCode.ReferenceOuter)
        {
            int index = 1;
            AssemblyToken depthToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                "外层变量指令需要父环境深度。");
            int depth = ParseNonNegativeInt(
                depthToken,
                lineNumber,
                "外层变量指令需要非负整数深度。");
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Comma,
                lineNumber,
                "外层变量指令的两个操作数需要用 ',' 分隔。");
            AssemblyToken slotToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                "外层变量指令需要槽索引。");
            int slot = ParseNonNegativeInt(
                slotToken,
                lineNumber,
                "外层变量指令需要非负整数槽索引。");
            EnsureEndOfLine(tokens, index, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber,
                argumentCount: slot,
                argumentCountColumn: slotToken.Column,
                firstNumber: depth);
        }
        else if (code == OpCode.LoadField ||
                 code == OpCode.StoreField ||
                 code == OpCode.SetStructField ||
                 code == OpCode.SetReferenceField)
        {
            int index = 1;
            AssemblyToken fieldToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                "字段指令需要非负字段下标。");
            int fieldIndex = ParseNonNegativeInt(
                fieldToken,
                lineNumber,
                "字段指令需要非负字段下标。");
            EnsureEndOfLine(tokens, index, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber,
                firstNumber: fieldIndex);
        }
        else if (code == OpCode.CallIndirect ||
                 code == OpCode.Defer)
        {
            int index = 1;
            AssemblyToken argumentToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                OpCodeInfo.GetMnemonic(code) +
                " 需要非负整数实参数量。");
            int argumentCount = ParseNonNegativeInt(
                argumentToken,
                lineNumber,
                OpCodeInfo.GetMnemonic(code) +
                " 需要非负整数实参数量。");
            EnsureEndOfLine(tokens, index, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber,
                argumentCount: argumentCount,
                argumentCountColumn: argumentToken.Column);
        }
        else if (definition.OperandCount == 0)
        {
            EnsureEndOfLine(tokens, 1, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber);
        }
        else if (definition.OperandCount == 1)
        {
            int index = 1;
            AssemblyToken symbolToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Identifier,
                lineNumber,
                "该指令需要一个标识符操作数。");
            EnsureEndOfLine(tokens, index, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber,
                symbolToken.Text,
                symbolToken.Column);
        }
        else
        {
            int index = 1;
            AssemblyToken symbolToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Identifier,
                lineNumber,
                "该指令的第一个操作数需要符号名。");
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Comma,
                lineNumber,
                "该指令的两个操作数需要用 ',' 分隔。");
            AssemblyToken argumentToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                "该指令的第二个操作数必须是非负整数。");
            int argumentCount = ParseNonNegativeInt(
                argumentToken,
                lineNumber,
                "该指令的第二个操作数必须是非负整数。");
            EnsureEndOfLine(tokens, index, lineNumber);
            instruction = new AssemblyInstruction(
                code,
                lineNumber,
                symbolToken.Text,
                symbolToken.Column,
                argumentCount,
                argumentToken.Column);
        }

        int instructionIndex = function.Instructions.Count;
        AssemblyPendingLocation? pending =
            function.PendingLocation;

        if (pending is not null)
        {
            function.DebugSpans.Add(new DebugSpan(
                instructionIndex,
                pending.FileId,
                pending.Line,
                pending.Column,
                pending.Offset));
            function.PendingLocation = null;
        }

        function.Instructions.Add(instruction);
        function.BodyStarted = true;
    }

    private void ParseEndFunction(
        AssemblySourceLine line,
        AssemblyFunction function)
    {
        IReadOnlyList<AssemblyToken> tokens = line.Tokens;
        int lineNumber = line.LineNumber;
        int index = 1;
        EnsureEndOfLine(tokens, index, lineNumber);

        if (function.PendingLocation is not null)
        {
            AssemblyPendingLocation pending =
                function.PendingLocation;
            throw Error(
                pending.SourceLine,
                pending.SourceColumn,
                ".loc 后没有指令。");
        }

        foreach (AssemblyLabel label in function.Labels.Values)
        {
            if (label.InstructionIndex >=
                function.Instructions.Count)
            {
                throw Error(
                    label.Line,
                    label.Column,
                    "标签后必须有指令。");
            }
        }

        if (function.Instructions.Count == 0)
        {
            throw Error(
                function.Line,
                function.Column,
                "函数至少需要一条指令。");
        }

        _inFunction = false;
        _currentFunction = null;
    }

    private int ResolveEntryFunction()
    {
        if (!_hasEntry)
        {
            throw Error(1, 1, "缺少 .entry 指令。");
        }

        if (!_functionIndexes.TryGetValue(
                _entryName,
                out int functionId))
        {
            throw Error(
                _entryLine,
                _entryColumn,
                "入口函数 '" + _entryName + "' 未定义。");
        }

        AssemblyFunction function = _functions[functionId];

        if (function.Parameters.Count != 0)
        {
            throw Error(
                _entryLine,
                _entryColumn,
                "入口函数必须没有参数。");
        }

        if (function.ReturnType != TypeRef.Void)
        {
            throw Error(
                _entryLine,
                _entryColumn,
                "入口函数必须返回 void。");
        }

        return functionId;
    }

    private BytecodeModule BuildModule(int entryFunctionId)
    {
        var constants = new Value[_constants.Count];

        for (int index = 0; index < _constants.Count; index++)
        {
            constants[index] = _constants[index].Value;
        }

        var globals = new GlobalInfo[_globals.Count];

        for (int index = 0; index < _globals.Count; index++)
        {
            AssemblyGlobal global = _globals[index];
            globals[index] = new GlobalInfo(
                global.Name,
                global.Type);
        }

        bool hasDebugInfo = _files.Count > 0;
        var functions = new FunctionInfo[_functions.Count];
        var functionSpans =
            new List<IReadOnlyList<DebugSpan>>(_functions.Count);

        for (int index = 0; index < _functions.Count; index++)
        {
            AssemblyFunction function = _functions[index];
            Instruction[] instructions =
                ResolveInstructions(function);
            functions[index] = new FunctionInfo(
                function.Name,
                function.ReturnType,
                function.Parameters
                    .Select(parameter => parameter.Type)
                    .ToArray(),
                function.Parameters
                    .Select(parameter => parameter.Name)
                    .ToArray(),
                function.Locals
                    .Select(local => local.Type)
                    .ToArray(),
                function.Locals
                    .Select(local => local.Name)
                    .ToArray(),
                instructions);

            if (hasDebugInfo)
            {
                functionSpans.Add(function.DebugSpans.ToArray());
            }
        }

        DebugInfo? debugInfo = hasDebugInfo
            ? new DebugInfo(_files.ToArray(), functionSpans)
            : null;

        var module = new BytecodeModule(
            _precision,
            entryFunctionId,
            constants,
            globals,
            functions,
            debugInfo);

        ModuleValidator.Validate(module);
        return module;
    }

    private Instruction[] ResolveInstructions(
        AssemblyFunction function)
    {
        var resolved =
            new Instruction[function.Instructions.Count];

        for (int index = 0;
             index < function.Instructions.Count;
             index++)
        {
            resolved[index] = ResolveInstruction(
                function,
                function.Instructions[index]);
        }

        return resolved;
    }

    private Instruction ResolveInstruction(
        AssemblyFunction function,
        AssemblyInstruction instruction)
    {
        switch (instruction.Code)
        {
            case OpCode.Push:
                return new Instruction(
                    instruction.Code,
                    ResolveConstant(instruction));

            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
            case OpCode.ReferenceLocal:
                return new Instruction(
                    instruction.Code,
                    ResolveLocal(function, instruction));

            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.InitGlobal:
            case OpCode.ReferenceGlobal:
                return new Instruction(
                    instruction.Code,
                    ResolveGlobal(instruction));

            case OpCode.Jump:
            case OpCode.JumpIfFalse:
                return new Instruction(
                    instruction.Code,
                    ResolveLabel(function, instruction));

            case OpCode.Call:
            {
                int functionId = ResolveFunction(instruction);
                AssemblyFunction target = _functions[functionId];
                CheckArgumentCount(
                    instruction,
                    target.Parameters.Count,
                    "函数 '" + instruction.SymbolName + "'");
                return new Instruction(
                    instruction.Code,
                    functionId,
                    instruction.ArgumentCount);
            }

            case OpCode.CallBuiltin:
            {
                int builtinId = ResolveBuiltin(instruction);
                BuiltinDescriptor descriptor =
                    BuiltinCatalog.GetById((BuiltinId)builtinId);
                CheckArgumentCount(
                    instruction,
                    descriptor.Arity,
                    "内置函数 '" + descriptor.Symbol + "'");
                return new Instruction(
                    instruction.Code,
                    builtinId,
                    instruction.ArgumentCount);
            }

            case OpCode.FunctionRef:
                return new Instruction(
                    instruction.Code,
                    ResolveFunction(instruction));

            case OpCode.BuiltinRef:
                return new Instruction(
                    instruction.Code,
                    ResolveBuiltin(instruction));

            case OpCode.CallIndirect:
                return new Instruction(
                    instruction.Code,
                    instruction.ArgumentCount);

            case OpCode.Defer:
                return new Instruction(
                    instruction.Code,
                    instruction.ArgumentCount);

            case OpCode.MakeClosure:
                return new Instruction(
                    instruction.Code,
                    ResolveFunction(instruction));

            case OpCode.LoadOuter:
            case OpCode.StoreOuter:
            case OpCode.ReferenceOuter:
                return new Instruction(
                    instruction.Code,
                    instruction.FirstNumber ??
                    throw Error(
                        instruction.Line,
                        instruction.SymbolColumn,
                        "外层变量指令缺少深度。"),
                    instruction.ArgumentCount);

            case OpCode.LoadField:
            case OpCode.StoreField:
            case OpCode.SetStructField:
            case OpCode.SetReferenceField:
                return new Instruction(
                    instruction.Code,
                    instruction.FirstNumber ??
                    throw Error(
                        instruction.Line,
                        instruction.SymbolColumn,
                        "字段指令缺少字段下标。"));

            case OpCode.NewObject:
                return new Instruction(
                    instruction.Code,
                    ResolveTypeConstant(instruction),
                    instruction.ArgumentCount);

            case OpCode.DefaultValue:
                return new Instruction(
                    instruction.Code,
                    ResolveTypeConstant(instruction));

            case OpCode.Convert:
            {
                string symbol = instruction.SymbolName!;

                if (!TypeRefInfo.TryParseKeyword(
                        symbol,
                        out TypeRef targetType) ||
                    !TypeRefInfo.IsCastTarget(targetType))
                {
                    throw Error(
                        instruction.Line,
                        instruction.SymbolColumn,
                        "convert 指令需要有效的目标类型，实际为 '" +
                        symbol + "'。");
                }

                return new Instruction(
                    instruction.Code,
                    TypeRefInfo.GetScalarCode(targetType));
            }

            case OpCode.ArrayNew:
            case OpCode.ArrayNewFixed:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementType(instruction),
                    instruction.ArgumentCount);

            case OpCode.ArrayRepeat:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementType(instruction));

            case OpCode.ArrayRepeatFixed:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementType(instruction),
                    instruction.ArgumentCount);

            case OpCode.ArrayNewTyped:
            case OpCode.ArrayNewFixedTyped:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementTypeConstant(instruction),
                    instruction.ArgumentCount);

            case OpCode.ArrayRepeatTyped:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementTypeConstant(instruction));

            case OpCode.ArrayRepeatFixedTyped:
                return new Instruction(
                    instruction.Code,
                    ResolveArrayElementTypeConstant(instruction),
                    instruction.ArgumentCount);

            case OpCode.ResultErr:
                return new Instruction(
                    instruction.Code,
                    ResolveResultTypeConstant(instruction));

            default:
                return new Instruction(instruction.Code);
        }
    }

    private int ResolveArrayElementType(
        AssemblyInstruction instruction)
    {
        string symbol = instruction.SymbolName!;

        if (!TypeRefInfo.TryParseKeyword(
                symbol,
                out TypeRef elementType) ||
            !TypeRefInfo.IsValueType(elementType))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "数组指令需要有效的标量元素类型，实际为 '" +
                symbol + "'。");
        }

        return TypeRefInfo.GetScalarCode(elementType);
    }

    private int ResolveArrayElementTypeConstant(
        AssemblyInstruction instruction)
    {
        int index = ResolveConstant(instruction);
        Value descriptor = _constants[index].Value;

        if (!descriptor.IsType)
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "数组创建指令需要 type 类型常量，实际为 '" +
                instruction.SymbolName + "'。");
        }

        TypeRef elementType = descriptor.AsType();

        if (!TypeRefInfo.IsValid(elementType) ||
            !TypeRefInfo.IsValueType(elementType) ||
            elementType.IsArray)
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "数组创建指令的类型常量不是有效的非数组元素类型。");
        }

        return index;
    }

    private int ResolveResultTypeConstant(
        AssemblyInstruction instruction)
    {
        int index = ResolveConstant(instruction);
        Value descriptor = _constants[index].Value;

        if (!descriptor.IsType ||
            !descriptor.AsType().IsResult)
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "Result 指令需要 Result 类型常量，实际为 '" +
                instruction.SymbolName + "'。");
        }

        return index;
    }

    private int ResolveTypeConstant(
        AssemblyInstruction instruction)
    {
        int index = ResolveConstant(instruction);
        Value descriptor = _constants[index].Value;

        if (!descriptor.IsType)
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "指令需要 type 类型常量，实际为 '" +
                instruction.SymbolName + "'。");
        }

        TypeRef type = descriptor.AsType();

        if (!TypeRefInfo.IsValid(type) ||
            TypeRefInfo.ContainsTypeParameter(type) ||
            TypeRefInfo.ContainsUserTypeReference(type))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "指令的类型常量无效。");
        }

        return index;
    }

    private int ResolveConstant(AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!_constantIndexes.TryGetValue(name, out int index))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未定义的常量 '" + name + "'。");
        }

        return index;
    }

    private int ResolveLocal(
        AssemblyFunction function,
        AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!function.SlotIndexes.TryGetValue(name, out int index))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未定义的局部变量或参数 '" + name + "'。");
        }

        return index;
    }

    private int ResolveGlobal(AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!_globalIndexes.TryGetValue(name, out int index))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未定义的全局变量 '" + name + "'。");
        }

        return index;
    }

    private int ResolveLabel(
        AssemblyFunction function,
        AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!function.Labels.TryGetValue(
                name,
                out AssemblyLabel? label))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未定义的标签 '" + name + "'。");
        }

        return label.InstructionIndex;
    }

    private int ResolveFunction(AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!_functionIndexes.TryGetValue(name, out int index))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未定义的函数 '" + name + "'。");
        }

        return index;
    }

    private int ResolveBuiltin(AssemblyInstruction instruction)
    {
        string name = instruction.SymbolName!;

        if (!BuiltinCatalog.TryGetBySymbol(
                name,
                out BuiltinDescriptor descriptor))
        {
            throw Error(
                instruction.Line,
                instruction.SymbolColumn,
                "未知的内置函数符号 '" + name + "'。");
        }

        return (int)descriptor.Id;
    }

    private void CheckArgumentCount(
        AssemblyInstruction instruction,
        int expected,
        string target)
    {
        if (instruction.ArgumentCount == expected)
        {
            return;
        }

        throw Error(
            instruction.Line,
            instruction.ArgumentCountColumn,
            target + " 需要 " + expected +
            " 个参数，但提供了 " +
            instruction.ArgumentCount + " 个。");
    }

    private TypeRef ParseType(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        bool allowVoid,
        string context,
        string missingMessage)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind == AssemblyTokenKind.Ampersand)
        {
            index++;
            TypeRef targetType = ParseType(
                tokens,
                ref index,
                lineNumber,
                allowVoid: false,
                context + "引用目标",
                context + "引用类型需要目标类型。");

            try
            {
                return TypeRef.ReferenceOf(targetType);
            }
            catch (ArgumentException exception)
            {
                throw Error(
                    lineNumber,
                    token.Column,
                    "引用类型无效：" + exception.Message);
            }
        }

        if (token.Kind == AssemblyTokenKind.Identifier &&
            token.Text == "fn")
        {
            return ParseFunctionType(
                tokens,
                ref index,
                lineNumber,
                context);
        }

        if (token.Kind == AssemblyTokenKind.Identifier &&
            token.Text == "Result")
        {
            TypeRef resultType = ParseResultType(
                tokens,
                ref index,
                lineNumber,
                context);

            if (TokenAt(tokens, index).Kind ==
                AssemblyTokenKind.LeftBracket)
            {
                index++;
                Expect(
                    tokens,
                    ref index,
                    AssemblyTokenKind.RightBracket,
                    lineNumber,
                    "数组类型需要 '[]'。");
                resultType = TypeRef.DynamicArrayOf(resultType);

                if (TokenAt(tokens, index).Kind ==
                    AssemblyTokenKind.LeftBracket)
                {
                    throw Error(
                        lineNumber,
                        TokenAt(tokens, index).Column,
                        "暂不支持嵌套数组类型。");
                }
            }

            return resultType;
        }

        if (token.Kind == AssemblyTokenKind.LeftParen)
        {
            TypeRef functionType = ParseParenthesizedFunctionType(
                tokens,
                ref index,
                lineNumber,
                context);
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.LeftBracket,
                lineNumber,
                "函数类型数组需要 '[]'。");
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.RightBracket,
                lineNumber,
                "函数类型数组需要 '[]'。");

            if (TokenAt(tokens, index).Kind ==
                AssemblyTokenKind.LeftBracket)
            {
                throw Error(
                    lineNumber,
                    TokenAt(tokens, index).Column,
                    "暂不支持嵌套数组类型。");
            }

            return TypeRef.DynamicArrayOf(functionType);
        }

        if (token.Kind == AssemblyTokenKind.LeftBracket)
        {
            index++;
            AssemblyToken elementToken = TokenAt(tokens, index);
            TypeRef elementType;

            if (elementToken.Kind == AssemblyTokenKind.LeftParen)
            {
                elementType = ParseParenthesizedFunctionType(
                    tokens,
                    ref index,
                    lineNumber,
                    context);
            }
            else if (elementToken.Kind == AssemblyTokenKind.Identifier &&
                     elementToken.Text == "Result")
            {
                elementType = ParseResultType(
                    tokens,
                    ref index,
                    lineNumber,
                    context);
            }
            else if (elementToken.Kind == AssemblyTokenKind.Identifier &&
                     !TypeRefInfo.TryParseKeyword(
                         elementToken.Text,
                         out _))
            {
                string name = ParseQualifiedName(
                    tokens,
                    ref index,
                    lineNumber,
                    "固定长度数组需要元素类型。");

                if (!_declaredTypes.TryGetValue(
                        name,
                        out TypeRef? declaredType))
                {
                    throw Error(
                        lineNumber,
                        elementToken.Column,
                        context + "引用了未声明的用户类型 '" +
                        name + "'。");
                }

                elementType = declaredType;
            }
            else if (elementToken.Kind != AssemblyTokenKind.Identifier)
            {
                throw Error(
                    lineNumber,
                    elementToken.Column,
                    "固定长度数组需要标量或括号函数元素类型。");
            }
            else
            {
                index++;

                if (!TypeRefInfo.TryParseKeyword(
                        elementToken.Text,
                        out elementType) ||
                    !TypeRefInfo.IsValueType(elementType))
                {
                    throw Error(
                        lineNumber,
                        elementToken.Column,
                        context + "元素类型无效：'" +
                        elementToken.Text + "'。");
                }
            }

            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Semicolon,
                lineNumber,
                "固定长度数组类型需要 ';'。");
            AssemblyToken lengthToken = Expect(
                tokens,
                ref index,
                AssemblyTokenKind.Number,
                lineNumber,
                "固定长度数组长度必须是非负整数。");
            int length = ParseNonNegativeInt(
                lengthToken,
                lineNumber,
                "固定长度数组长度必须是非负整数。");
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.RightBracket,
                lineNumber,
                "固定长度数组类型需要 ']'。");

            if (TokenAt(tokens, index).Kind ==
                AssemblyTokenKind.LeftBracket)
            {
                throw Error(
                    lineNumber,
                    TokenAt(tokens, index).Column,
                    "暂不支持嵌套数组类型。");
            }

            return TypeRef.FixedArrayOf(elementType, length);
        }

        if (token.Kind == AssemblyTokenKind.Identifier &&
            !TypeRefInfo.TryParseKeyword(token.Text, out _))
        {
            string name = ParseQualifiedName(
                tokens,
                ref index,
                lineNumber,
                missingMessage);

            if (!_declaredTypes.TryGetValue(name, out TypeRef? userType))
            {
                throw Error(
                    lineNumber,
                    token.Column,
                    context + "引用了未声明的用户类型 '" + name + "'。");
            }

            if (TokenAt(tokens, index).Kind ==
                AssemblyTokenKind.LeftBracket)
            {
                index++;
                Expect(
                    tokens,
                    ref index,
                    AssemblyTokenKind.RightBracket,
                    lineNumber,
                    "数组类型需要 '[]'。");
                userType = TypeRef.DynamicArrayOf(userType);

                if (TokenAt(tokens, index).Kind ==
                    AssemblyTokenKind.LeftBracket)
                {
                    throw Error(
                        lineNumber,
                        TokenAt(tokens, index).Column,
                        "暂不支持嵌套数组类型。");
                }
            }

            return userType;
        }

        if (token.Kind != AssemblyTokenKind.Identifier)
        {
            throw Error(
                lineNumber,
                token.Column,
                missingMessage);
        }

        index++;

        if (!TypeRefInfo.TryParseKeyword(
                token.Text,
                out TypeRef type))
        {
            throw Error(
                lineNumber,
                token.Column,
                context + "类型无效：'" + token.Text + "'。");
        }

        if (TokenAt(tokens, index).Kind ==
            AssemblyTokenKind.LeftBracket)
        {
            index++;
            Expect(
                tokens,
                ref index,
                AssemblyTokenKind.RightBracket,
                lineNumber,
                "数组类型需要 '[]'。");

            if (type == TypeRef.Void)
            {
                throw Error(
                    lineNumber,
                    token.Column,
                    "数组元素类型不能是 void。");
            }

            type = TypeRef.DynamicArrayOf(type);

            if (TokenAt(tokens, index).Kind ==
                AssemblyTokenKind.LeftBracket)
            {
                throw Error(
                    lineNumber,
                    TokenAt(tokens, index).Column,
                    "暂不支持嵌套数组类型。");
            }
        }

        if (!allowVoid && type == TypeRef.Void)
        {
            throw Error(
                lineNumber,
                token.Column,
                context + "类型不能是 void。");
        }

        return type;
    }

    private TypeRef ParseParenthesizedFunctionType(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        string context)
    {
        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.LeftParen,
            lineNumber,
            "函数类型数组需要 '('。");

        AssemblyToken functionToken = TokenAt(tokens, index);

        if (functionToken.Kind != AssemblyTokenKind.Identifier ||
            functionToken.Text != "fn")
        {
            throw Error(
                lineNumber,
                functionToken.Column,
                "括号内的数组元素类型必须是函数类型。");
        }

        TypeRef functionType = ParseFunctionType(
            tokens,
            ref index,
            lineNumber,
            context);
        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.RightParen,
            lineNumber,
            "函数类型数组需要 ')'。");
        return functionType;
    }

    private TypeRef ParseResultType(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        string context)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind != AssemblyTokenKind.Identifier ||
            token.Text != "Result")
        {
            throw Error(
                lineNumber,
                token.Column,
                context + "类型无效：缺少 Result。");
        }

        index++;

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Less,
            lineNumber,
            "Result 类型需要类型实参。");

        TypeRef argumentType = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: false,
            context,
            "Result 类型需要类型实参。");

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Greater,
            lineNumber,
            "Result 类型需要 '>'。");

        try
        {
            return TypeRef.ResultOf(argumentType);
        }
        catch (ArgumentException exception)
        {
            throw Error(
                lineNumber,
                token.Column,
                "Result 类型实参无效：" + exception.Message);
        }
    }

    private TypeRef ParseFunctionType(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        int lineNumber,
        string context)
    {
        AssemblyToken start = TokenAt(tokens, index);
        index++;
        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.LeftParen,
            lineNumber,
            "函数类型需要 '('。");

        var parameterTypes = new List<TypeRef>();

        if (TokenAt(tokens, index).Kind !=
            AssemblyTokenKind.RightParen)
        {
            while (true)
            {
                parameterTypes.Add(ParseType(
                    tokens,
                    ref index,
                    lineNumber,
                    allowVoid: false,
                    context + "函数参数",
                    "函数类型需要参数类型。"));

                if (TokenAt(tokens, index).Kind ==
                    AssemblyTokenKind.Comma)
                {
                    index++;
                    continue;
                }

                break;
            }
        }

        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.RightParen,
            lineNumber,
            "函数类型需要 ')'。");
        Expect(
            tokens,
            ref index,
            AssemblyTokenKind.Arrow,
            lineNumber,
            "函数类型需要 '->'。");

        TypeRef returnType = ParseType(
            tokens,
            ref index,
            lineNumber,
            allowVoid: true,
            context + "函数返回",
            "函数类型需要返回类型。");

        try
        {
            return TypeRef.FunctionTypeOf(
                parameterTypes,
                returnType);
        }
        catch (ArgumentException exception)
        {
            throw Error(
                lineNumber,
                start.Column,
                "无效的函数类型：" + exception.Message);
        }
    }

    private AssemblyToken Expect(
        IReadOnlyList<AssemblyToken> tokens,
        ref int index,
        AssemblyTokenKind kind,
        int lineNumber,
        string message)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind != kind)
        {
            throw Error(lineNumber, token.Column, message);
        }

        index++;
        return token;
    }

    private void EnsureEndOfLine(
        IReadOnlyList<AssemblyToken> tokens,
        int index,
        int lineNumber)
    {
        AssemblyToken token = TokenAt(tokens, index);

        if (token.Kind != AssemblyTokenKind.EndOfLine)
        {
            throw Error(
                lineNumber,
                token.Column,
                "该行末尾有多余内容。");
        }
    }

    private static AssemblyToken TokenAt(
        IReadOnlyList<AssemblyToken> tokens,
        int index)
    {
        if (index >= 0 && index < tokens.Count)
        {
            return tokens[index];
        }

        return tokens[^1];
    }

    private int ParseNonNegativeInt(
        AssemblyToken token,
        int lineNumber,
        string message)
    {
        if (!int.TryParse(
                token.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int value) ||
            value < 0)
        {
            throw Error(lineNumber, token.Column, message);
        }

        return value;
    }

    private int ParsePositiveInt(
        AssemblyToken token,
        int lineNumber,
        string message)
    {
        int value = ParseNonNegativeInt(
            token,
            lineNumber,
            message);

        if (value == 0)
        {
            throw Error(lineNumber, token.Column, message);
        }

        return value;
    }

    private AssemblyException Error(
        int line,
        int column,
        string message)
    {
        return new AssemblyException(
            _filePath,
            line,
            column,
            message);
    }
}
