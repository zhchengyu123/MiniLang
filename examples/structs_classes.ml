struct Point {
    x: i32;
    y: i32;

    fn sum() -> i32 {
        return this.x + this.y;
    }

    fn move(dx: i32) -> void {
        this.x = this.x + dx;
    }
}

class Person {
    name: string;
    age: i32;

    fn birthday() -> void {
        this.age = this.age + 1;
    }
}

fn makePoint(x: i32) -> Point {
    return new Point(x, x + 1);
}

fn pointSum(point: Point) -> i32 {
    return point.sum();
}

var point = new Point(2, 3);
var copy = point;
copy.move(5);
print(point.sum());
print(copy.sum());
print(point.x);
print(pointSum(copy));

var person = new Person("Ada", 30);
person.birthday();
print(person.name);
print(person.age);

var nobody: Person = null;
print(nobody == null);
print(nobody != person);

var empty = new Point();
print(empty.sum());

var points = [new Point(1, 2), new Point(3, 4)];
var item = points[1];
print(item.sum());

var made = makePoint(4);
print(made.sum());
