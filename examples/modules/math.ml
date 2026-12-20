import "util.ml";

var factor: i32 = 3;

fn add(a: i32, b: i32) -> i32 {
    return a + b;
}

fn scaledAdd(a: i32, b: i32) -> i32 {
    return util.twice(a + b) + factor;
}
