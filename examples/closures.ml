fn makeCounter() -> fn() -> i32 {
    var count = 0;

    return fn () -> i32 {
        count = count + 1;
        return count;
    };
}

fn makeAdder(base: i32) -> fn(i32) -> i32 {
    return fn (value: i32) -> i32 {
        return base + value;
    };
}

var counter = makeCounter();
print(counter());
print(counter());

var addTen = makeAdder(10);
print(addTen(5));

{
    var value = 3;
    var read = fn () -> i32 { return value; };
    print(read());
    value = 7;
    print(read());
}
