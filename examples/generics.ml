fn identity<T>(value: T) -> T {
    var copy: T = value;
    return copy;
}

fn apply<T>(callback: fn(T) -> T, value: T) -> T {
    return callback(value);
}

fn first<T>(values: T[], index: i32) -> T {
    return values[index];
}

fn makeArray<T>() -> T[] {
    return [];
}

fn add<T>(a: T, b: T) -> T {
    return a + b;
}

fn wrap<T>(value: T) -> fn() -> T {
    return fn () -> T { return value; };
}

fn increment(value: i32) -> i32 {
    return value + 1;
}

print(identity(1));
print(identity(1.5));
print(identity(true));
print(identity("hello"));
print(apply(increment, 10));

var values: i32[] = [3, 7, 11];
print(first(values, 1));
var empty: i32[] = makeArray();
print(len(empty));

print(add(1int, 2int));
print(add(1.5real, 2.5real));
print(add(1int, 2.5real));

var wrapped = wrap(42);
print(wrapped());
var identityInt: fn(i32) -> i32 = identity;
print(identityInt(9));
