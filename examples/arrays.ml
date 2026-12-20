// 数组示例：字面量、索引、动态数组函数和引用语义。

var values: i32[] = [10i32, 20i32, 30i32];

print(len(values));
print(values[1]);

values[1] = 25i32;
push(values, 40i32);
print(values[3]);
print(pop(values));
print(len(values));

insert(values, 1, 15i32);
print(values[1]);
print(remove(values, 1));
print(contains(values, 25i32));
print(indexOf(values, 30i32));

var empty: i32[] = [];
print(isEmpty(empty));

var repeated: i32[] = [7i32; 3];
print(len(repeated));
