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
    private void LoadLocal(CallFrame frame, int slot)
    {
        FunctionEnvironment environment = frame.Environment;

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "局部变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化。");
        }

        Push(environment.GetValue(slot));
    }

    private void StoreLocal(CallFrame frame, int slot)
    {
        Value value = Pop(frame);
        FunctionEnvironment environment = frame.Environment;
        TypeRef expectedType = environment.GetSlotType(slot);

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的局部变量 '" +
                environment.GetSlotName(slot) + "'。");
        }

        environment.SetValue(slot, value);
    }

    private FunctionEnvironment GetOuterEnvironment(
        CallFrame frame,
        int depth)
    {
        FunctionEnvironment? environment = frame.Environment;

        for (int index = 0; index < depth; index++)
        {
            environment = environment.Parent;

            if (environment is null)
            {
                throw RuntimeError(
                    "外层环境深度 " + depth + " 超出当前可用的闭包环境。");
            }
        }

        return environment;
    }

    private void ExecuteLoadOuter(
        CallFrame frame,
        Instruction instruction)
    {
        int depth = instruction.Operand1;
        int slot = instruction.Operand2;
        FunctionEnvironment environment =
            GetOuterEnvironment(frame, depth);

        if (slot < 0 || slot >= environment.SlotCount)
        {
            throw RuntimeError("load_outer 的槽索引超出范围。");
        }

        if (!environment.IsInitialized(slot))
        {
            throw RuntimeError(
                "外层变量 '" + environment.GetSlotName(slot) +
                "' 尚未初始化。");
        }

        Push(environment.GetValue(slot));
    }

    private void ExecuteStoreOuter(
        CallFrame frame,
        Instruction instruction)
    {
        int depth = instruction.Operand1;
        int slot = instruction.Operand2;
        Value value = Pop(frame);
        FunctionEnvironment environment =
            GetOuterEnvironment(frame, depth);

        if (slot < 0 || slot >= environment.SlotCount)
        {
            throw RuntimeError("store_outer 的槽索引超出范围。");
        }

        TypeRef expectedType = environment.GetSlotType(slot);

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入外层变量 '" +
                environment.GetSlotName(slot) + "'，需要 " +
                TypeName(expectedType) + "。");
        }

        environment.SetValue(slot, value);
    }

    private void LoadGlobal(int slot)
    {
        if (!_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 尚未初始化。");
        }

        Push(_globalValues[slot]);
    }

    private void StoreGlobal(CallFrame frame, int slot)
    {
        if (!_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 尚未初始化，不能赋值。");
        }

        Value value = Pop(frame);
        TypeRef expectedType = _module.Globals[slot].Type;

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的全局变量 '" +
                _module.Globals[slot].Name + "'。");
        }

        _globalValues[slot] = value;
    }

    private void InitGlobal(CallFrame frame, int slot)
    {
        if (_globalInitialized[slot])
        {
            throw RuntimeError(
                "全局变量 '" + _module.Globals[slot].Name +
                "' 已经初始化。");
        }

        Value value = Pop(frame);
        TypeRef expectedType = _module.Globals[slot].Type;

        if (value.Type != expectedType)
        {
            throw RuntimeError(
                "不能把 " + TypeName(value.Type) + " 值存入 " +
                TypeName(expectedType) + " 类型的全局变量 '" +
                _module.Globals[slot].Name + "'。");
        }

        _globalValues[slot] = value;
        _globalInitialized[slot] = true;
    }

    private void Push(Value value)
    {
        if (_options.MaxOperandStack is int maxOperandStack &&
            _stack.Count >= maxOperandStack)
        {
            throw RuntimeError(
                "超过最大操作数栈大小 " + maxOperandStack + "。");
        }

        _stack.Add(value);
    }

    private Value CreateIntegerValue(
        TypeRef type,
        BigInteger value)
    {
        if (type == TypeRef.Int)
        {
            return Value.FromInt(value);
        }

        if (!TypeRefInfo.TryGetFixedIntegerRange(
                type,
                out BigInteger min,
                out BigInteger max))
        {
            throw new InvalidOperationException(
                "类型不是整数类型：" + TypeName(type) + "。");
        }

        if (value < min || value > max)
        {
            throw RuntimeError(
                "结果超出 " + TypeName(type) + " 的范围。");
        }

        return Value.FromFixedInteger(type, value);
    }

    private Value Pop(CallFrame frame)
    {
        if (_stack.Count <= frame.StackBase)
        {
            throw RuntimeError("操作数栈下溢。");
        }

        Value value = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return value;
    }

    private void EnsureStack(CallFrame frame, int count)
    {
        if (_stack.Count - frame.StackBase < count)
        {
            throw RuntimeError("操作数栈下溢。");
        }
    }

    private (Value Left, Value Right) PopBinaryOperands(
        CallFrame frame)
    {
        EnsureStack(frame, 2);
        Value right = Pop(frame);
        Value left = Pop(frame);
        return (left, right);
    }

    private Value[] PopArguments(
        CallFrame frame,
        int count)
    {
        EnsureStack(frame, count);
        var arguments = new Value[count];

        for (int index = count - 1; index >= 0; index--)
        {
            arguments[index] = Pop(frame);
        }

        return arguments;
    }
}
