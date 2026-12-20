fn divide(a: i32, b: i32) -> Result<i32> {
    if (b == 0) {
        return err(error("division by zero"));
    }
    return ok(a / b);
}

fn unwrapOr<T>(value: Result<T>, fallback: T) -> T {
    if (isOk(value)) {
        return unwrap(value);
    }
    return fallback;
}

fn wrap<T>(value: T) -> Result<T> {
    return ok(value);
}

var result = divide(10, 2);
print(isOk(result));
print(unwrap(result));

var failed = divide(1, 0);
print(isErr(failed));
print(errorMessage(unwrapError(failed)));
print(unwrapOr(failed, -1));

var results: Result<i32>[] = [ok(1), failed];
print(isOk(results[0]));
print(isErr(results[1]));

var nested = wrap(ok(5));
print(unwrap(unwrap(nested)));
var typeResult = ok(typeof(1));
print(unwrap(typeResult));
