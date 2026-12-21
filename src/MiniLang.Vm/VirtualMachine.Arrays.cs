using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using MiniLang.Core;
using MiniLang.Core.Builtins;
using MiniLang.Core.Bytecode;
using MiniLang.Numerics;

namespace MiniLang.Vm;

public sealed partial class VirtualMachine
{
    private void ExecuteArrayNew(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int count)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            count > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + count +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        Value[] values = PopArguments(frame, count);

        foreach (Value value in values)
        {
            EnsureArrayElementType(
                value,
                elementType,
                "数组字面量元素");
        }

        var array = new ArrayValue(
            TypeRef.DynamicArrayOf(elementType));

        foreach (Value value in values)
        {
            array.Add(value);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayNewFixed(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewFixedTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayNewFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayNewFixedWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int length)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            length > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + length +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        Value[] values = PopArguments(frame, length);

        foreach (Value value in values)
        {
            EnsureArrayElementType(
                value,
                elementType,
                "固定长度数组元素");
        }

        var array = new ArrayValue(
            TypeRef.FixedArrayOf(elementType, length),
            initializeDefaults: false);

        for (int index = 0; index < values.Length; index++)
        {
            array.Set(index, values[index]);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayRepeat(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatWithElementType(frame, elementType);
    }

    private void ExecuteArrayRepeatTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatWithElementType(frame, elementType);
    }

    private void ExecuteArrayRepeatWithElementType(
        CallFrame frame,
        TypeRef elementType)
    {
        EnsureStack(frame, 2);
        Value countValue = Pop(frame);
        Value elementValue = Pop(frame);

        EnsureArrayElementType(
            elementValue,
            elementType,
            "数组重复元素");

        if (!TypeRefInfo.IsInteger(countValue.Type))
        {
            throw RuntimeError(
                "数组重复数量必须是整数类型，实际为 " +
                TypeName(countValue.Type) + "。");
        }

        BigInteger countBig = countValue.AsInteger();

        if (countBig < 0)
        {
            throw RuntimeError(
                "数组长度不能为负数：" + countBig + "。");
        }

        if (_options.MaxArrayLength is int maxArrayLength &&
            countBig > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + countBig +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        int count = (int)countBig;
        var array = new ArrayValue(
            TypeRef.DynamicArrayOf(elementType));

        for (int index = 0; index < count; index++)
        {
            array.Add(elementValue);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayRepeatFixed(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayRepeatFixedTyped(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef elementType = GetTypedArrayElementTypeOperand(
            instruction.Operand1);
        ExecuteArrayRepeatFixedWithElementType(
            frame,
            elementType,
            instruction.Operand2);
    }

    private void ExecuteArrayRepeatFixedWithElementType(
        CallFrame frame,
        TypeRef elementType,
        int length)
    {
        EnsureStack(frame, 1);
        Value elementValue = Pop(frame);

        if (_options.MaxArrayLength is int maxArrayLength &&
            length > maxArrayLength)
        {
            throw RuntimeError(
                "数组长度 " + length +
                " 超过最大数组长度 " + maxArrayLength + "。");
        }

        EnsureArrayElementType(
            elementValue,
            elementType,
            "数组重复元素");

        var array = new ArrayValue(
            TypeRef.FixedArrayOf(elementType, length),
            initializeDefaults: false);

        for (int index = 0; index < length; index++)
        {
            array.Set(index, elementValue);
        }

        Push(Value.FromArray(array));
    }

    private void ExecuteArrayLen(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "len");

        Push(Value.FromInt(new BigInteger(array.Count)));
    }

    private void ExecuteArrayGet(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "数组下标读取");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        Push(array[index]);
    }

    private void ExecuteArraySet(CallFrame frame)
    {
        EnsureStack(frame, 3);
        Value value = Pop(frame);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "数组下标赋值");

        TypeRef elementType = GetArrayElementType(array);
        EnsureArrayElementType(value, elementType, "数组下标赋值");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        array.Set(index, value);
    }

    private void ExecuteArrayPush(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "push");

        RequireDynamicArray(array, "push");
        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            "push 元素");
        EnsureArrayCapacity(array);

        array.Add(value);
    }

    private void ExecuteArrayPop(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "pop");

        RequireDynamicArray(array, "pop");

        if (array.Count == 0)
        {
            throw RuntimeError("不能对空数组执行 pop。");
        }

        Push(array.RemoveAt(array.Count - 1));
    }

    private void ExecuteArrayInsert(CallFrame frame)
    {
        EnsureStack(frame, 3);
        Value value = Pop(frame);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "insert");

        RequireDynamicArray(array, "insert");
        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            "insert 元素");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: true,
            "插入位置");

        EnsureArrayCapacity(array);
        array.Insert(index, value);
    }

    private void ExecuteArrayRemove(CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value indexValue = Pop(frame);
        Value arrayValue = Pop(frame);
        ArrayValue array = RequireArray(arrayValue, "remove");

        RequireDynamicArray(array, "remove");

        int index = ResolveArrayIndex(
            indexValue,
            array.Count,
            allowEnd: false,
            "数组下标");

        Push(array.RemoveAt(index));
    }

    private void ExecuteArrayClear(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "clear");

        RequireDynamicArray(array, "clear");
        array.Clear();
    }

    private void ExecuteArrayIsEmpty(CallFrame frame)
    {
        ArrayValue array = RequireArray(
            Pop(frame),
            "isEmpty");

        Push(Value.FromBool(array.Count == 0));
    }

    private void ExecuteArrayContains(
        CallFrame frame,
        bool indexOf)
    {
        EnsureStack(frame, 2);
        Value value = Pop(frame);
        Value arrayValue = Pop(frame);
        string operation = indexOf ? "indexOf" : "contains";
        ArrayValue array = RequireArray(arrayValue, operation);

        EnsureArrayElementType(
            value,
            GetArrayElementType(array),
            operation + " 元素");

        int found = -1;

        for (int index = 0; index < array.Count; index++)
        {
            if (ValuesEqual(array[index], value))
            {
                found = index;
                break;
            }
        }

        if (indexOf)
        {
            Push(Value.FromInt(new BigInteger(found)));
        }
        else
        {
            Push(Value.FromBool(found >= 0));
        }
    }

    private TypeRef GetArrayElementTypeOperand(int code)
    {
        if (!TypeRefInfo.TryGetScalarType(
                code,
                out TypeRef elementType) ||
            !TypeRefInfo.IsValueType(elementType))
        {
            throw RuntimeError(
                "无效的数组元素类型编码 " + code + "。");
        }

        return elementType;
    }

    private TypeRef GetTypedArrayElementTypeOperand(int constantIndex)
    {
        if (constantIndex < 0 ||
            constantIndex >= _module.Constants.Count)
        {
            throw RuntimeError(
                "数组元素类型常量索引超出范围：" + constantIndex + "。");
        }

        Value descriptor = _module.Constants[constantIndex];

        if (!descriptor.IsType)
        {
            throw RuntimeError(
                "数组元素类型常量必须是 type 值。");
        }

        TypeRef elementType = descriptor.AsType();

        if (!TypeRefInfo.IsValid(elementType) ||
            !TypeRefInfo.IsValueType(elementType) ||
            elementType.IsArray)
        {
            throw RuntimeError(
                "无效的数组元素类型 " + TypeName(elementType) + "。");
        }

        return elementType;
    }

    private ArrayValue RequireArray(
        Value value,
        string operation)
    {
        if (!value.IsArray)
        {
            throw RuntimeError(
                "数组操作 " + operation + " 需要数组值，实际为 " +
                TypeName(value.Type) + "。");
        }

        return value.AsArray();
    }

    private static TypeRef GetArrayElementType(ArrayValue array)
    {
        return array.Type.ElementType ??
            throw new InvalidOperationException(
                "数组类型缺少元素类型。");
    }

    private void EnsureArrayElementType(
        Value value,
        TypeRef elementType,
        string context)
    {
        if (value.Type != elementType)
        {
            throw RuntimeError(
                context + "的类型为 " +
                TypeName(value.Type) +
                "，但数组元素类型是 " +
                TypeName(elementType) + "。");
        }
    }

    private void RequireDynamicArray(
        ArrayValue array,
        string operation)
    {
        if (array.Type.IsFixedArray)
        {
            throw RuntimeError(
                "固定长度数组不支持 " + operation + " 操作。");
        }
    }

    private void EnsureArrayCapacity(ArrayValue array)
    {
        if (_options.MaxArrayLength is int maxArrayLength &&
            array.Count >= maxArrayLength)
        {
            throw RuntimeError(
                "数组长度超过最大数组长度 " + maxArrayLength + "。");
        }
    }

    private int ResolveArrayIndex(
        Value indexValue,
        int count,
        bool allowEnd,
        string context)
    {
        if (!TypeRefInfo.IsInteger(indexValue.Type))
        {
            throw RuntimeError(
                context + "必须是整数类型，实际为 " +
                TypeName(indexValue.Type) + "。");
        }

        BigInteger index = indexValue.AsInteger();

        if (index < 0)
        {
            throw RuntimeError(
                context + "不能为负数：" + index + "。");
        }

        if (index > count ||
            (!allowEnd && index == count))
        {
            throw RuntimeError(
                context + " " + index +
                " 超出范围，当前数组长度为 " + count + "。");
        }

        return (int)index;
    }
}
