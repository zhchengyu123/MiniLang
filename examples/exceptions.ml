fn show(value: string) -> void {
    print(value);
}

fn handler() -> void {
    var p: panicValue = recover();
    if (p != noPanic) {
        print("recovered");
    }
}

fn cleanup() -> void {
    print("cleanup");
}

fn guard<T>(value: T) -> T {
    defer cleanup();
    return value;
}

fn work() -> void {
    defer show("defer one");
    defer handler();
    print("before panic");
    panic("boom");
    print("unreachable");
}

print(recover() == noPanic);
print(typeof(noPanic));
var panics: panicValue[] = [noPanic, noPanic];
print(panics[1] == noPanic);
work();
print("after");
print(guard(5));
