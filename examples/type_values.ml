// 类型值、typeof 表达式与类型表达式示例。

var sample: [i32; 2] = [10, 20];
var typeValue: type = typeof(sample);

print(typeValue);
print(typeValue == typeof(sample));
print(toString(typeof(1.5)));

var copy: typeof(sample) = [30, 40];
print(copy[1]);
print(typeof(typeof(30)));

fn first(value: typeof(sample)) -> i32 {
    return value[0];
}

print(first(copy));
