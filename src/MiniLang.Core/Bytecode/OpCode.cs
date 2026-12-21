namespace MiniLang.Core.Bytecode;

/// <summary>
/// 字节码操作码。
/// 数值与 .mlbc 文件中的操作码字节保持一致。
/// </summary>
public enum OpCode : byte
{
    /// <summary>压入常量；操作数：常量索引。</summary>
    Push = 0x00,

    /// <summary>丢弃栈顶。</summary>
    Pop = 0x01,

    /// <summary>复制栈顶。</summary>
    Dup = 0x02,

    /// <summary>压入局部变量；操作数：槽索引。</summary>
    LoadLocal = 0x03,

    /// <summary>弹出并存入局部变量；操作数：槽索引。</summary>
    StoreLocal = 0x04,

    /// <summary>压入全局变量；操作数：全局槽索引。</summary>
    LoadGlobal = 0x05,

    /// <summary>弹出并存入全局变量；操作数：全局槽索引。</summary>
    StoreGlobal = 0x06,

    /// <summary>标记全局变量已初始化；操作数：全局槽索引。</summary>
    InitGlobal = 0x07,

    /// <summary>数值加法。</summary>
    Add = 0x08,

    /// <summary>数值减法。</summary>
    Sub = 0x09,

    /// <summary>数值乘法。</summary>
    Mul = 0x0A,

    /// <summary>数值除法。</summary>
    Div = 0x0B,

    /// <summary>整数取模（int 或固定宽度整数）。</summary>
    Mod = 0x0C,

    /// <summary>数值取相反数。</summary>
    Neg = 0x0D,

    /// <summary>乘方；底数为数值，指数为整数类型。</summary>
    Pow = 0x0E,

    /// <summary>相等比较。</summary>
    Eq = 0x0F,

    /// <summary>不等比较。</summary>
    Ne = 0x10,

    /// <summary>小于比较。</summary>
    Lt = 0x11,

    /// <summary>小于等于比较。</summary>
    Le = 0x12,

    /// <summary>大于比较。</summary>
    Gt = 0x13,

    /// <summary>大于等于比较。</summary>
    Ge = 0x14,

    /// <summary>布尔非。</summary>
    Not = 0x15,

    /// <summary>整数转换为实数。</summary>
    IntToReal = 0x16,

    /// <summary>无条件跳转；操作数：目标指令索引。</summary>
    Jump = 0x17,

    /// <summary>栈顶为 false 时跳转；操作数：目标指令索引。</summary>
    JumpIfFalse = 0x18,

    /// <summary>调用用户函数；操作数：函数索引、实参数量。</summary>
    Call = 0x19,

    /// <summary>调用内置函数；操作数：内置函数 ID、实参数量。</summary>
    CallBuiltin = 0x1A,

    /// <summary>从有返回值的函数返回。</summary>
    Return = 0x1B,

    /// <summary>从 void 函数返回。</summary>
    ReturnVoid = 0x1C,

    /// <summary>显式类型转换；操作数：目标类型编码。</summary>
    Convert = 0x1D,

    /// <summary>
    /// 创建可变长度数组；操作数：元素标量类型编码、元素数量。
    /// 操作数栈顶的 count 个值按顺序成为数组元素。
    /// </summary>
    ArrayNew = 0x1E,

    /// <summary>
    /// 创建重复元素的可变长度数组；操作数：元素标量类型编码。
    /// 栈顶依次为元素值、重复数量。
    /// </summary>
    ArrayRepeat = 0x1F,

    /// <summary>取得数组长度。</summary>
    ArrayLen = 0x20,

    /// <summary>按下标读取数组元素。</summary>
    ArrayGet = 0x21,

    /// <summary>按下标写入数组元素。</summary>
    ArraySet = 0x22,

    /// <summary>在数组末尾追加元素。</summary>
    ArrayPush = 0x23,

    /// <summary>弹出并返回数组末尾元素。</summary>
    ArrayPop = 0x24,

    /// <summary>在指定位置插入元素。</summary>
    ArrayInsert = 0x25,

    /// <summary>删除并返回指定位置的元素。</summary>
    ArrayRemove = 0x26,

    /// <summary>清空数组。</summary>
    ArrayClear = 0x27,

    /// <summary>判断数组是否为空。</summary>
    ArrayIsEmpty = 0x28,

    /// <summary>判断数组是否包含某个元素。</summary>
    ArrayContains = 0x29,

    /// <summary>查找元素在数组中的第一个下标，不存在时返回 -1。</summary>
    ArrayIndexOf = 0x2A,

    /// <summary>
    /// 创建固定长度数组；操作数：元素标量类型编码、固定长度。
    /// 操作数栈顶的 length 个值按顺序成为数组元素。
    /// </summary>
    ArrayNewFixed = 0x2B,

    /// <summary>
    /// 创建重复元素的固定长度数组；操作数：元素标量类型编码、固定长度。
    /// 栈顶为元素值。
    /// </summary>
    ArrayRepeatFixed = 0x2C,

    /// <summary>压入用户函数引用；操作数：函数索引。</summary>
    FunctionRef = 0x2D,

    /// <summary>压入内置函数引用；操作数：内置函数 ID。</summary>
    BuiltinRef = 0x2E,

    /// <summary>通过函数值调用；操作数：实参数量。</summary>
    CallIndirect = 0x2F,

    /// <summary>创建闭包，捕获当前环境；操作数：函数索引。</summary>
    MakeClosure = 0x30,

    /// <summary>读取外层变量；操作数：父环境深度、槽索引。</summary>
    LoadOuter = 0x31,

    /// <summary>写入外层变量；操作数：父环境深度、槽索引。</summary>
    StoreOuter = 0x32,

    /// <summary>按类型值常量创建可变长度数组；操作数：类型常量索引、元素数量。</summary>
    ArrayNewTyped = 0x33,

    /// <summary>按类型值常量创建重复元素数组；操作数：类型常量索引。</summary>
    ArrayRepeatTyped = 0x34,

    /// <summary>按类型值常量创建固定长度数组；操作数：类型常量索引、固定长度。</summary>
    ArrayNewFixedTyped = 0x35,

    /// <summary>按类型值常量创建重复元素固定数组；操作数：类型常量索引、固定长度。</summary>
    ArrayRepeatFixedTyped = 0x36,

    /// <summary>把成功值包装为 Result.Ok。</summary>
    ResultOk = 0x37,

    /// <summary>把错误值包装为 Result.Err；操作数：Result 类型常量索引。</summary>
    ResultErr = 0x38,

    /// <summary>判断 Result 是否为 Ok。</summary>
    ResultIsOk = 0x39,

    /// <summary>判断 Result 是否为 Err。</summary>
    ResultIsErr = 0x3A,

    /// <summary>解包 Result 的成功值；Err 时触发 panic。</summary>
    ResultUnwrap = 0x3B,

    /// <summary>解包 Result 的错误值；Ok 时触发 panic。</summary>
    ResultUnwrapError = 0x3C,

    /// <summary>读取 error 的消息字符串。</summary>
    ErrorMessage = 0x3D,

    /// <summary>注册延迟调用；操作数：实参数量。</summary>
    Defer = 0x3E,

    /// <summary>触发 panic；栈顶是 string 消息。</summary>
    Panic = 0x3F,

    /// <summary>尝试恢复 panic，压入 panicValue。</summary>
    Recover = 0x40,

    /// <summary>压入 noPanic 常量。</summary>
    NoPanic = 0x41,

    /// <summary>创建 struct 或 class 实例；操作数：类型常量索引、字段数量。</summary>
    NewObject = 0x42,

    /// <summary>压入指定类型的默认值；操作数：类型常量索引。</summary>
    DefaultValue = 0x43,

    /// <summary>检查栈顶 class 引用非 null；null 时触发 panic。</summary>
    CheckNotNull = 0x44,

    /// <summary>读取字段；操作数：字段下标。</summary>
    LoadField = 0x45,

    /// <summary>写入 class 字段；操作数：字段下标。</summary>
    StoreField = 0x46,

    /// <summary>复制 struct 并替换字段；操作数：字段下标。</summary>
    SetStructField = 0x47,

    /// <summary>解引用内部 struct 引用，压入被引用的 struct 值。</summary>
    LoadReference = 0x48,

    /// <summary>通过引用替换 struct 字段；操作数：字段下标。</summary>
    SetReferenceField = 0x49,

    /// <summary>创建指向当前栈帧局部变量槽的内部引用；操作数：槽下标。</summary>
    ReferenceLocal = 0x4A,

    /// <summary>创建指向全局变量槽的内部引用；操作数：全局槽下标。</summary>
    ReferenceGlobal = 0x4B,

    /// <summary>创建指向外层栈帧局部变量槽的内部引用；操作数：环境深度、槽下标。</summary>
    ReferenceOuter = 0x4C
}
