import sys
import os
sys.stdin = open(os.path.join(os.path.dirname(__file__), "treeheight.txt"), "r")

T = int(input())
for t_c in range(1, T+1):
    N = int(input())
    arr = list(map(int, input().split()))
    mh = max(arr)

    odd = 0
    even = 0

    for h in arr:
        diff = mh - h
        even += diff // 2
        odd += diff % 2

    while even > odd + 1:
        even -= 1
        odd += 2

    if even > odd:
        ans = even * 2
    elif odd > even:
        ans = odd * 2 - 1
    else:
        ans = even + odd

    print(f'#{t_c} {ans}')

