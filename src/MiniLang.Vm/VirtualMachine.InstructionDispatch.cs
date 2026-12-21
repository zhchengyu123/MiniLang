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
    private void ExecuteInstruction(
        CallFrame frame,
        Instruction instruction)
    {
        switch (instruction.Code)
        {
            case OpCode.Push:
                Push(_module.Constants[instruction.Operand1]);
                break;

            case OpCode.Pop:
                Pop(frame);
                break;

            case OpCode.Dup:
                EnsureStack(frame, 1);
                Push(_stack[^1]);
                break;

            case OpCode.LoadLocal:
                LoadLocal(frame, instruction.Operand1);
                break;

            case OpCode.StoreLocal:
                StoreLocal(frame, instruction.Operand1);
                break;

            case OpCode.LoadGlobal:
                LoadGlobal(instruction.Operand1);
                break;

            case OpCode.StoreGlobal:
                StoreGlobal(frame, instruction.Operand1);
                break;

            case OpCode.InitGlobal:
                InitGlobal(frame, instruction.Operand1);
                break;

            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
                ExecuteNumericBinary(frame, instruction.Code);
                break;

            case OpCode.Mod:
                ExecuteModulo(frame);
                break;

            case OpCode.Neg:
                ExecuteNegate(frame);
                break;

            case OpCode.Pow:
                ExecutePower(frame);
                break;

            case OpCode.Eq:
                ExecuteEquality(frame, negate: false);
                break;

            case OpCode.Ne:
                ExecuteEquality(frame, negate: true);
                break;

            case OpCode.Lt:
            case OpCode.Le:
            case OpCode.Gt:
            case OpCode.Ge:
                ExecuteRelational(frame, instruction.Code);
                break;

            case OpCode.Not:
                ExecuteNot(frame);
                break;

            case OpCode.IntToReal:
                ExecuteIntToReal(frame);
                break;

            case OpCode.Convert:
                ExecuteConvert(frame, instruction.Operand1);
                break;

            case OpCode.ArrayNew:
                ExecuteArrayNew(frame, instruction);
                break;

            case OpCode.ArrayNewFixed:
                ExecuteArrayNewFixed(frame, instruction);
                break;

            case OpCode.ArrayNewTyped:
                ExecuteArrayNewTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeat:
                ExecuteArrayRepeat(frame, instruction);
                break;

            case OpCode.ArrayRepeatTyped:
                ExecuteArrayRepeatTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeatFixed:
                ExecuteArrayRepeatFixed(frame, instruction);
                break;

            case OpCode.ArrayNewFixedTyped:
                ExecuteArrayNewFixedTyped(frame, instruction);
                break;

            case OpCode.ArrayRepeatFixedTyped:
                ExecuteArrayRepeatFixedTyped(frame, instruction);
                break;

            case OpCode.ArrayLen:
                ExecuteArrayLen(frame);
                break;

            case OpCode.ArrayGet:
                ExecuteArrayGet(frame);
                break;

            case OpCode.ArraySet:
                ExecuteArraySet(frame);
                break;

            case OpCode.ArrayPush:
                ExecuteArrayPush(frame);
                break;

            case OpCode.ArrayPop:
                ExecuteArrayPop(frame);
                break;

            case OpCode.ArrayInsert:
                ExecuteArrayInsert(frame);
                break;

            case OpCode.ArrayRemove:
                ExecuteArrayRemove(frame);
                break;

            case OpCode.ArrayClear:
                ExecuteArrayClear(frame);
                break;

            case OpCode.ArrayIsEmpty:
                ExecuteArrayIsEmpty(frame);
                break;

            case OpCode.ArrayContains:
                ExecuteArrayContains(frame, indexOf: false);
                break;

            case OpCode.ArrayIndexOf:
                ExecuteArrayContains(frame, indexOf: true);
                break;

            case OpCode.ResultOk:
                ExecuteResultOk(frame);
                break;

            case OpCode.ResultErr:
                ExecuteResultErr(frame, instruction);
                break;

            case OpCode.ResultIsOk:
                ExecuteResultIsOk(frame, expected: true);
                break;

            case OpCode.ResultIsErr:
                ExecuteResultIsOk(frame, expected: false);
                break;

            case OpCode.ResultUnwrap:
                ExecuteResultUnwrap(frame, unwrapError: false);
                break;

            case OpCode.ResultUnwrapError:
                ExecuteResultUnwrap(frame, unwrapError: true);
                break;

            case OpCode.ErrorMessage:
                ExecuteErrorMessage(frame);
                break;

            case OpCode.Defer:
                ExecuteDefer(frame, instruction);
                break;

            case OpCode.Panic:
                ExecutePanic(frame);
                break;

            case OpCode.Recover:
                ExecuteRecover(frame);
                break;

            case OpCode.NoPanic:
                Push(Value.FromNoPanic());
                break;

            case OpCode.NewObject:
                ExecuteNewObject(frame, instruction);
                break;

            case OpCode.DefaultValue:
                ExecuteDefaultValue(frame, instruction);
                break;

            case OpCode.CheckNotNull:
                ExecuteCheckNotNull(frame);
                break;

            case OpCode.LoadField:
                ExecuteLoadField(frame, instruction);
                break;

            case OpCode.StoreField:
                ExecuteStoreField(frame, instruction);
                break;

            case OpCode.SetStructField:
                ExecuteSetStructField(frame, instruction);
                break;

            case OpCode.LoadReference:
                ExecuteLoadReference(frame);
                break;

            case OpCode.SetReferenceField:
                ExecuteSetReferenceField(frame, instruction);
                break;

            case OpCode.ReferenceLocal:
                ExecuteReferenceLocal(frame, instruction);
                break;

            case OpCode.ReferenceGlobal:
                ExecuteReferenceGlobal(frame, instruction);
                break;

            case OpCode.ReferenceOuter:
                ExecuteReferenceOuter(frame, instruction);
                break;

            case OpCode.Jump:
                frame.InstructionIndex = instruction.Operand1;
                break;

            case OpCode.JumpIfFalse:
                ExecuteJumpIfFalse(frame, instruction.Operand1);
                break;

            case OpCode.Call:
                ExecuteCall(frame, instruction);
                break;

            case OpCode.CallBuiltin:
                ExecuteBuiltinCall(frame, instruction);
                break;

            case OpCode.FunctionRef:
                ExecuteFunctionRef(instruction);
                break;

            case OpCode.BuiltinRef:
                ExecuteBuiltinRef(instruction);
                break;

            case OpCode.CallIndirect:
                ExecuteCallIndirect(frame, instruction);
                break;

            case OpCode.MakeClosure:
                ExecuteMakeClosure(frame, instruction);
                break;

            case OpCode.LoadOuter:
                ExecuteLoadOuter(frame, instruction);
                break;

            case OpCode.StoreOuter:
                ExecuteStoreOuter(frame, instruction);
                break;

            case OpCode.Return:
                ExecuteReturn(frame, returnVoid: false);
                break;

            case OpCode.ReturnVoid:
                ExecuteReturn(frame, returnVoid: true);
                break;

            default:
                throw RuntimeError(
                    "未知的操作码 " + (byte)instruction.Code + "。");
        }
    }

    private void ExecuteJumpIfFalse(
        CallFrame frame,
        int target)
    {
        Value condition = Pop(frame);

        if (condition.Type != TypeRef.Bool)
        {
            throw RuntimeError(
                "jump_if_false 需要 bool 条件，实际为 " +
                TypeName(condition.Type) + "。");
        }

        if (!condition.AsBool())
        {
            frame.InstructionIndex = target;
        }
    }
}
