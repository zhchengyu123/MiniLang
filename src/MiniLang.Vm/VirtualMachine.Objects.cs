using MiniLang.Core;
using MiniLang.Core.Bytecode;

namespace MiniLang.Vm;

public sealed partial class VirtualMachine
{
    private void ExecuteNewObject(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef type = GetTypeConstantOperand(
            instruction.Operand1,
            "new_object");

        if (!type.IsUserType)
        {
            throw RuntimeError(
                "new_object 的类型常量必须是 struct 或 class，实际为 " +
                TypeName(type) + "。");
        }

        if (instruction.Operand2 < 0)
        {
            throw RuntimeError("new_object 的字段数量不能为负数。");
        }

        Value[] fields = PopArguments(frame, instruction.Operand2);
        Value value = type.IsUserClass
            ? Value.FromClass(new ClassValue(type, fields))
            : Value.FromStruct(new StructValue(type, fields));
        Push(value);
    }

    private void ExecuteDefaultValue(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef type = GetTypeConstantOperand(
            instruction.Operand1,
            "default_value");

        try
        {
            Push(ValueDefaults.Create(type));
        }
        catch (InvalidOperationException exception)
        {
            throw RuntimeError(exception.Message);
        }
    }

    private void ExecuteCheckNotNull(CallFrame frame)
    {
        EnsureStack(frame, 1);
        Value value = _stack[^1];

        if (!value.IsClass)
        {
            throw RuntimeError(
                "check_not_null 需要 class 引用，实际为 " +
                TypeName(value.Type) + "。");
        }

        if (value.IsNull)
        {
            RaisePanic("不能访问 null class 引用的字段或调用实例方法。");
        }
    }

    private void ExecuteLoadField(
        CallFrame frame,
        Instruction instruction)
    {
        Value receiver = Pop(frame);

        if (receiver.IsClass)
        {
            ClassValue classValue = RequireClass(
                receiver,
                "读取字段",
                allowNull: false) ??
                throw new InvalidOperationException(
                    "非 null class 引用必须包含实例。");
            Value field = GetField(
                classValue.Fields,
                instruction.Operand1,
                classValue.Type,
                "读取字段");
            Push(field);
            return;
        }

        if (receiver.IsStruct)
        {
            StructValue structValue = receiver.AsStruct();
            Push(GetField(
                structValue.Fields,
                instruction.Operand1,
                structValue.Type,
                "读取字段"));
            return;
        }

        throw RuntimeError(
            "load_field 需要 struct 或 class 接收者，实际为 " +
            TypeName(receiver.Type) + "。");
    }

    private void ExecuteStoreField(
        CallFrame frame,
        Instruction instruction)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value receiver = Pop(frame);

        if (!receiver.IsClass)
        {
            throw RuntimeError(
                "store_field 只支持 class 接收者，实际为 " +
                TypeName(receiver.Type) + "。");
        }

        ClassValue classValue = RequireClass(
            receiver,
            "写入字段",
            allowNull: false) ??
            throw new InvalidOperationException(
                "非 null class 引用必须包含实例。");
        EnsureFieldIndex(
            instruction.Operand1,
            classValue.FieldCount,
            classValue.Type,
            "写入字段");
        classValue.SetField(instruction.Operand1, value);
    }

    private void ExecuteSetStructField(
        CallFrame frame,
        Instruction instruction)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value receiver = Pop(frame);

        if (!receiver.IsStruct)
        {
            throw RuntimeError(
                "set_struct_field 需要 struct 接收者，实际为 " +
                TypeName(receiver.Type) + "。");
        }

        StructValue structValue = receiver.AsStruct();
        EnsureFieldIndex(
            instruction.Operand1,
            structValue.FieldCount,
            structValue.Type,
            "写入字段");
        Push(Value.FromStruct(
            structValue.WithField(instruction.Operand1, value)));
    }

    private void ExecuteReferenceLocal(
        CallFrame frame,
        Instruction instruction)
    {
        Push(CreateLocalReference(frame, instruction.Operand1));
    }

    private void ExecuteReferenceGlobal(
        CallFrame frame,
        Instruction instruction)
    {
        Push(CreateGlobalReference(frame, instruction.Operand1));
    }

    private void ExecuteReferenceOuter(
        CallFrame frame,
        Instruction instruction)
    {
        Push(CreateOuterReference(
            frame,
            instruction.Operand1,
            instruction.Operand2));
    }

    private void ExecuteLoadReference(CallFrame frame)
    {
        Value reference = Pop(frame);

        if (!reference.IsReference)
        {
            throw RuntimeError(
                "load_reference 需要内部 reference 值，实际为 " +
                TypeName(reference.Type) + "。");
        }

        Push(reference.AsReference().GetValue());
    }

    private void ExecuteSetReferenceField(
        CallFrame frame,
        Instruction instruction)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value referenceValue = Pop(frame);

        if (!referenceValue.IsReference)
        {
            throw RuntimeError(
                "set_reference_field 需要内部 reference 值，实际为 " +
                TypeName(referenceValue.Type) + "。");
        }

        ReferenceValue reference = referenceValue.AsReference();
        Value current = reference.GetValue();

        if (!current.IsStruct)
        {
            throw RuntimeError(
                "set_reference_field 的引用目标不是 struct。");
        }

        StructValue structValue = current.AsStruct();
        EnsureFieldIndex(
            instruction.Operand1,
            structValue.FieldCount,
            structValue.Type,
            "写入字段");
        reference.SetValue(Value.FromStruct(
            structValue.WithField(instruction.Operand1, value)));
    }

    private Value CreateLocalReference(CallFrame frame, int slot)
    {
        FunctionEnvironment environment = frame.Environment;
        TypeRef type = environment.GetSlotType(slot);
        RequireStructReferenceTarget(type, "局部变量");

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "局部变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化，不能作为 struct 接收者。");
        }

        return Value.FromReference(new ReferenceValue(
            type,
            () => environment.GetValue(slot),
            value => environment.SetValue(slot, value)));
    }

    private Value CreateGlobalReference(CallFrame frame, int slot)
    {
        if (slot < 0 || slot >= _globalValues.Length)
        {
            throw RuntimeError(
                "reference_global 的全局槽索引超出范围：" + slot + "。");
        }

        TypeRef type = _module.Globals[slot].Type;
        RequireStructReferenceTarget(type, "全局变量");

        if (!_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 尚未初始化，不能作为 struct 接收者。");
        }

        return Value.FromReference(new ReferenceValue(
            type,
            () => _globalValues[slot],
            value => _globalValues[slot] = value));
    }

    private Value CreateOuterReference(
        CallFrame frame,
        int depth,
        int slot)
    {
        FunctionEnvironment environment = GetOuterEnvironment(frame, depth);

        if (slot < 0 || slot >= environment.SlotCount)
        {
            throw RuntimeError(
                "reference_outer 的槽索引超出范围：" + slot + "。");
        }

        TypeRef type = environment.GetSlotType(slot);
        RequireStructReferenceTarget(type, "外层变量");

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "外层变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化，不能作为 struct 接收者。");
        }

        return Value.FromReference(new ReferenceValue(
            type,
            () => environment.GetValue(slot),
            value => environment.SetValue(slot, value)));
    }

    private void RequireStructReferenceTarget(
        TypeRef type,
        string context)
    {
        if (!type.IsUserStruct)
        {
            throw RuntimeError(
                "struct 方法接收者的" + context + "类型必须是 struct，实际为 " +
                TypeName(type) + "。");
        }
    }

    private TypeRef GetTypeConstantOperand(
        int constantIndex,
        string operation)
    {
        if (constantIndex < 0 ||
            constantIndex >= _module.Constants.Count)
        {
            throw RuntimeError(
                operation + " 的类型常量索引超出范围：" +
                constantIndex + "。");
        }

        Value descriptor = _module.Constants[constantIndex];

        if (!descriptor.IsType)
        {
            throw RuntimeError(
                operation + " 的操作数必须是 type 值。");
        }

        TypeRef type = descriptor.AsType();

        if (!TypeRefInfo.IsValid(type) ||
            TypeRefInfo.ContainsTypeParameter(type))
        {
            throw RuntimeError(
                operation + " 包含无效的类型 " + TypeName(type) + "。");
        }

        return type;
    }

    private ClassValue? RequireClass(
        Value value,
        string operation,
        bool allowNull)
    {
        if (!value.IsClass)
        {
            throw RuntimeError(
                operation + " 需要 class 引用，实际为 " +
                TypeName(value.Type) + "。");
        }

        ClassValue? classValue = value.AsClass();

        if (classValue is null && !allowNull)
        {
            RaisePanic("不能访问 null class 引用的字段或调用实例方法。");
        }

        return classValue;
    }

    private Value GetField(
        IReadOnlyList<Value> fields,
        int index,
        TypeRef type,
        string operation)
    {
        EnsureFieldIndex(index, fields.Count, type, operation);
        return fields[index];
    }

    private void EnsureFieldIndex(
        int index,
        int count,
        TypeRef type,
        string operation)
    {
        if (index < 0 || index >= count)
        {
            throw RuntimeError(
                operation + " 的字段下标 " + index +
                " 超出类型 " + TypeName(type) +
                " 的字段数量 " + count + "。");
        }
    }
}
