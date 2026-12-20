fn increment(value: i32) -> i32 {
    return value + 1;
}

fn square(value: i32) -> i32 {
    return value * value;
}

fn applyAll(operations: (fn(i32) -> i32)[], value: i32) -> i32 {
    var result = value;
    var first = operations[0];
    var second = operations[1];
    result = first(result);
    result = second(result);
    return result;
}

fn makeOperations(base: i32) -> (fn(i32) -> i32)[] {
    return [
        fn (value: i32) -> i32 { return value + base; },
        fn (value: i32) -> i32 { return value * base; }
    ];
}

var operations: (fn(i32) -> i32)[] = [increment, square];
print(applyAll(operations, 3));
print(len(operations));
print(contains(operations, increment));
print(indexOf(operations, square));

operations[1] = increment;
print(applyAll(operations, 5));
push(operations, square);
print(len(operations));
print(typeof(operations));

var fixed: [(fn(i32) -> i32); 2] = [increment, square];
print(typeof(fixed));

var repeated: [(fn(i32) -> i32); 2] = [square; 2];
var repeatedOperation = repeated[1];
print(repeatedOperation(4));

var closures = makeOperations(10);
print(applyAll(closures, 3));
var firstClosure = closures[0];
print(firstClosure(4));
