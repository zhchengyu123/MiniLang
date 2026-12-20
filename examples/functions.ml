// 函数类型、函数值、匿名函数、内置函数值和函数重载示例。

fn add(a: i32, b: i32) -> i32 {
    return a + b;
}

fn add(a: f64, b: f64) -> f64 {
    return a + b;
}

fn increment(value: i32) -> i32 {
    return value + 1;
}

fn apply(operation: fn(i32) -> i32, value: i32) -> i32 {
    return operation(value);
}

var named: fn(i32, i32) -> i32 = add;
var inferred = increment;
var anonymous = fn (value: i32) -> i32 {
    return value * 2;
};
var openIncrement = fn (value: i32) {
    return value + 1;
};
var printer: fn(i32) -> void = print;

print(named(2, 3));
print(add(1.5, 2.5));
print(inferred(4));
print(apply(anonymous, 7));
print(openIncrement(8));
printer(9);
print(typeof(named));
