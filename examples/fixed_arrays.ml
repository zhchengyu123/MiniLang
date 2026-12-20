// 固定长度数组示例：长度属于类型，数组长度不可改变。

var values: [i32; 3] = [10, 20, 30];

print(len(values));
print(values[1]);

values[1] = 25;
print(values[1]);
print(contains(values, 25));
print(indexOf(values, 30));

var repeated: [i32; 2] = [7; 2];
print(len(repeated));
print(repeated[1]);

var empty: [i32; 0] = [];
print(len(empty));
