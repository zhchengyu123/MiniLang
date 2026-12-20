// 分支、for/while 循环以及 break/continue。
var sum = 0;
for (var i = 1; i <= 10; i = i + 1) {
    if (i == 8) {
        break;
    }
    if (i % 2 == 0) {
        continue;
    }
    sum = sum + i;
}
print(sum);

var n = 3;
while (n > 0) {
    print(n);
    n = n - 1;
}
