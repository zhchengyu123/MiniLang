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
    private void ExecuteResultOk(CallFrame frame)
    {
        Value value = Pop(frame);

        if (!TypeRefInfo.IsValueType(value.Type))
        {
            throw RuntimeError("Result.Ok 需要值类型。");
        }

        Push(Value.FromResult(ResultValue.Ok(value)));
    }

    private void ExecuteResultErr(
        CallFrame frame,
        Instruction instruction)
    {
        TypeRef resultType = GetResultTypeConstant(
            instruction.Operand1);
        Value error = Pop(frame);

        if (!error.IsError)
        {
            throw RuntimeError(
                "Result.Err 需要 error 值，实际为 " +
                TypeName(error.Type) + "。");
        }

        Push(Value.FromResult(
            ResultValue.ErrorOf(resultType, error)));
    }

    private void ExecuteResultIsOk(CallFrame frame, bool expected)
    {
        ResultValue result = PopResult(
            frame,
            expected ? "isOk" : "isErr");
        Push(Value.FromBool(result.IsOk == expected));
    }

    private void ExecuteResultUnwrap(
        CallFrame frame,
        bool unwrapError)
    {
        ResultValue result = PopResult(
            frame,
            unwrapError ? "unwrapError" : "unwrap");

        if (unwrapError)
        {
            if (result.IsOk)
            {
                RaisePanic("不能从 Ok 结果中解包错误。");
            }

            Push(result.Error);
            return;
        }

        if (!result.IsOk)
        {
            RaisePanic("不能从 Err 结果中解包成功值。");
        }

        Push(result.Value);
    }

    private void ExecuteErrorMessage(CallFrame frame)
    {
        Value value = Pop(frame);

        if (!value.IsError)
        {
            throw RuntimeError(
                "errorMessage 需要 error 值，实际为 " +
                TypeName(value.Type) + "。");
        }

        Push(Value.FromString(value.AsError()));
    }

    private TypeRef GetResultTypeConstant(int constantIndex)
    {
        if (constantIndex < 0 ||
            constantIndex >= _module.Constants.Count)
        {
            throw RuntimeError(
                "Result 类型常量索引超出范围：" +
                constantIndex + "。");
        }

        Value descriptor = _module.Constants[constantIndex];

        if (!descriptor.IsType ||
            !descriptor.AsType().IsResult)
        {
            throw RuntimeError(
                "Result 类型常量必须是 Result 类型值。");
        }

        return descriptor.AsType();
    }

    private ResultValue PopResult(CallFrame frame, string operation)
    {
        Value value = Pop(frame);

        if (!value.IsResult)
        {
            throw RuntimeError(
                operation + " 需要 Result 值，实际为 " +
                TypeName(value.Type) + "。");
        }

        return value.AsResult();
    }
}
