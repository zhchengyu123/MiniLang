using System.IO;
using MiniLang.Assembler;
using MiniLang.Compiler;
using MiniLang.Core;
using MiniLang.Core.Bytecode;
using MiniLang.Disassembler;
using Xunit;
using static MiniLang.Tests.TestCompiler;
using Workspace = MiniLang.Tests.TestWorkspace;

namespace MiniLang.Tests;

public sealed class StructClassTests
{
    [Fact]
    public void Struct_MethodsMutateReceiver_AndCopyPreservesOriginal()
    {
        string source = """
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

            fn bump(point: Point) -> void {
                point.x = point.x + 100;
            }

            var p = new Point(2, 3);
            var q = p;
            q.move(4);
            print(p.sum());
            print(q.sum());
            bump(p);
            print(p.x);
            print(q.x);
            """;

        Assert.Equal("5\n9\n2\n6\n", Run(source));
    }

    [Fact]
    public void Class_UsesReferenceSemantics_AndNullIsComparable()
    {
        string source = """
            class Box {
                value: i32;
                next: Box;

                fn bump() -> void {
                    this.value = this.value + 1;
                }
            }

            var first = new Box(1);
            var alias = first;
            alias.bump();
            print(first.value);
            var second = new Box(1);
            print(first == alias);
            print(first == second);
            var none: Box = null;
            print(none == null);
            print(none != first);
            print(first.next == null);
            """;

        Assert.Equal("2\ntrue\nfalse\ntrue\ntrue\ntrue\n", Run(source));
    }

    [Fact]
    public void ClassMethods_WorkThroughFieldsAndTemporaryReceivers()
    {
        string source = """
            class Node {
                value: i32;
                next: Node;

                fn bump() -> void {
                    this.value = this.value + 1;
                }

                fn set(value: i32) -> Node {
                    this.value = value;
                    return this;
                }
            }

            var root = new Node(1, new Node(2, null));
            root.next.bump();
            print(root.next.value);
            var returned = new Node(10, null).set(11);
            print(returned.value);
            """;

        Assert.Equal("3\n11\n", Run(source));
    }

    [Fact]
    public void New_UsesTrailingDefaults_AndNestedDefaultsWork()
    {
        string source = """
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

            class Holder {
                next: Holder;
                point: Point;
            }

            struct Panel {
                point: Point;
                points: [Point; 2];
                items: Point[];
                label: string;
            }

            var partial = new Point(7);
            print(partial.x);
            print(partial.y);
            var empty = new Point();
            print(empty.sum());

            var holder = new Holder();
            print(holder.next == null);
            print(holder.point.x);

            var panel = new Panel();
            print(panel.point.y);
            print(panel.points[1].x);
            print(len(panel.items));
            print(panel.label == "");

            var points = [new Point(1, 2), new Point(3, 4)];
            var item = points[1];
            item.move(1);
            print(item.sum());
            print(points[0].x);
            """;

        Assert.Equal(
            "7\n0\n0\ntrue\n0\n0\n0\n0\ntrue\n8\n1\n",
            Run(source));
    }

    [Fact]
    public void StructAndClassEquality_UsesFieldsAndIdentity()
    {
        string source = """
            struct Point {
                x: i32;
                y: i32;
            }

            class Box {
                value: i32;
            }

            print(new Point(1, 2) == new Point(1, 2));
            print(new Point(1, 2) != new Point(3, 4));
            var first = new Box();
            var alias = first;
            var other = new Box();
            print(first == alias);
            print(first == other);
            print(first != other);
            """;

        Assert.Equal(
            "true\ntrue\ntrue\nfalse\ntrue\n",
            Run(source));
    }

    [Fact]
    public void NullDereference_RaisesRecoverablePanic()
    {
        string source = """
            class Box {
                value: i32;

                fn read() -> i32 {
                    return this.value;
                }
            }

            fn handler() -> void {
                var recovered: panicValue = recover();

                if (recovered != noPanic) {
                    print("recovered");
                }
            }

            fn readField(box: Box) -> i32 {
                defer handler();
                return box.value;
            }

            fn callMethod(box: Box) -> i32 {
                defer handler();
                return box.read();
            }

            print(readField(null));
            print(callMethod(null));
            """;

        Assert.Equal(
            "recovered\n0\nrecovered\n0\n",
            Run(source));
    }

    [Fact]
    public void GenericsAndResult_WorkWithUserTypes()
    {
        string source = """
            struct Point {
                x: i32;
                y: i32;

                fn sum() -> i32 {
                    return this.x + this.y;
                }
            }

            fn identity<T>(value: T) -> T {
                return value;
            }

            fn wrap<T>(value: T) -> T[] {
                return [value];
            }

            var point = new Point(2, 5);
            print(identity(point).x);
            var values = wrap(point);
            var copied = values[0];
            print(copied.sum());
            var result: Result<Point> = ok(point);
            var unwrapped = unwrap(result);
            print(unwrapped.sum());
            print(typeof(point) == typeof(new Point(0, 0)));
            """;

        Assert.Equal("2\n7\n7\ntrue\n", Run(source));
    }

    [Fact]
    public void InferredReturnTypes_AndTypeValues_WorkWithUserTypes()
    {
        string source = """
            struct Point {
                x: i32;
                y: i32;

                fn sum() -> i32 {
                    return this.x + this.y;
                }
            }

            class Box {
                value: i32;
            }

            fn makePoint(value: i32) {
                return new Point(value, value + 1);
            }

            fn forward(point: Point) {
                return point;
            }

            var point = makePoint(3);
            var forwarded = forward(point);
            print(forwarded.sum());

            var pointType = typeof(point);
            print(pointType);
            print(pointType == typeof(new Point(0, 0)));
            print(pointType != typeof(new Box()));
            """;

        Assert.Equal("7\nPoint\ntrue\ntrue\n", Run(source));
    }

    [Fact]
    public void Modules_ExportTypesAndMethods()
    {
        using var workspace = new Workspace();
        workspace.Write(
            "shapes.ml",
            """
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

                fn rename(name: string) -> void {
                    this.name = name;
                }
            }

            struct Wrapper {
                point: Point;
            }

            fn makePoint(x: i32) -> Point {
                return new Point(x, x + 1);
            }

            fn pointSum(point: Point) -> i32 {
                return point.sum();
            }

            fn maybePerson(flag: bool) -> Person {
                if (flag) {
                    return new Person("Ada");
                }

                return null;
            }
            """);
        const string mainSource = """
            import "shapes.ml";

            var point = shapes.makePoint(3);
            print(point.sum());
            point.move(2);
            print(point.x);
            print(shapes.pointSum(point));
            var wrapper = new shapes.Wrapper(point);
            print(wrapper.point.x);
            var person = shapes.maybePerson(true);
            person.rename("Grace");
            print(person.name);
            var none = shapes.maybePerson(false);
            print(none == null);
            """;
        string mainPath = workspace.Write("main.ml", mainSource);
        BytecodeModule module = MiniLangCompiler.Compile(
            mainSource,
            new CompileOptions
            {
                FilePath = mainPath,
                IncludeDebugInfo = true
            });

        Assert.Equal(
            "7\n5\n9\n5\nGrace\ntrue\n",
            Run(module));
    }

    [Fact]
    public void BytecodeAssemblyRoundTrip_PreservesUserTypes()
    {
        string source = """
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

            class Box {
                point: Point;
            }

            fn make() -> Box {
                return new Box(new Point(3, 4));
            }

            var box = make();
            var initial = box.point;
            print(initial.sum());
            box.point = new Point(5, 6);
            var point = box.point;
            point.move(2);
            print(point.sum());
            """;

        BytecodeModule module = Compile(source);
        string expected = "7\n13\n";
        Assert.Equal(expected, Run(module));

        BytecodeModule reloaded = BytecodeSerializer.Deserialize(
            BytecodeSerializer.Serialize(module));
        Assert.Equal(expected, Run(reloaded));

        string assembly = MiniLangDisassembler.Disassemble(module);
        Assert.Contains(".type Point struct", assembly);
        Assert.Contains(".type Box class", assembly);
        Assert.Contains("&Point", assembly);

        BytecodeModule assembled = MiniLangAssembler.Assemble(assembly);
        Assert.Equal(expected, Run(assembled));
        Assert.Equal(
            BytecodeSerializer.Serialize(module),
            BytecodeSerializer.Serialize(assembled));
    }

    [Fact]
    public void Compile_RejectsInvalidStructAndClassUsage()
    {
        (string Source, string Message)[] cases =
        [
            (
                "struct Node { next: Node; } var node = new Node();",
                "struct 类型 'Node' 的字段 'next' 不能按值包含自身"),
            (
                "struct Node { children: [Node; 2]; } var node = new Node();",
                "struct 类型 'Node' 的字段 'children' 不能按值包含自身"),
            (
                "var value = null;",
                "无法推断 null 的类型"),
            (
                "struct Value { x: i32; } var value: Value = null;",
                "无法推断 null 的类型"),
            (
                "struct Value { x: i32; } fn read() -> i32 { return this.x; }",
                "this 只能在实例方法中使用"),
            (
                "struct Value { x: i32; fn x() -> i32 { return 1; } }",
                "与字段名重复"),
            (
                "struct Value { x: i32; fn read() -> i32 { return this.x; } } var value = new Value(1, 2);",
                "只有 1 个字段"),
            (
                "struct Value { x: i32; fn read() -> i32 { return this.x; } } fn test() -> i32 { var values = [new Value(1)]; return values[0].read(); }",
                "struct 方法目前只支持直接变量")
        ];

        foreach ((string source, string message) in cases)
        {
            CompileException error = Assert.Throws<CompileException>(
                () => Compile(source));
            Assert.Contains(message, error.ErrorMessage);
        }
    }
}
