import "math.ml";
import "util.ml";

print(math.add(2, 3));
print(math.scaledAdd(2, 3));
print(math.factor);

math.factor = 4;
print(math.scaledAdd(2, 3));
print(util.twice(6));

var operation: fn(i32, i32) -> i32 = math.add;
print(operation(4, 5));
