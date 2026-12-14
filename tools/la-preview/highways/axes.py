"""Choose guide lines for named corridors and inspect likely crossings."""
from collections import defaultdict
import math
from geo import length, process


def guides():
    data = process()

    def axis(route, index=0, reverse=False):
        _, points, lanes = data[route][index]
        if reverse:
            return points[::-1], lanes[::-1]
        return points, lanes

    def join(first, second):
        p, widths = first
        q, more = second
        return p + q, widths + [0] + more

    # Indices refer to the length-ranked, connected ways in the frozen extract.
    axes = {str(k): axis(k) for k in data if k not in (1, 58, 330)}
    axes["10w"] = join(axis(10, 2, True), axis(10, 4))
    for k in (22, 57, 60, 215):
        axes[str(k)+"b"] = axis(k, 2)
    for k in (126, 33):
        points, widths = axis(k)
        end = max(range(len(points)), key=lambda i: points[i][0])
        axes[str(k)] = points[:end+1], widths[:end]
    axes["101"] = join(([(85, 0), (84, 12)], [3]), axes["101"])
    return axes


def samples(points, widths):
    distance = 0
    for (x, y), (u, v), width in zip(points, points[1:], widths):
        step = math.hypot(u-x, v-y)
        count = max(1, math.ceil(step / .27))
        for j in range(count):
            yield x+(u-x)*j/count, y+(v-y)*j/count, distance+step*j/count, width
        distance += step
    yield *points[-1], distance, widths[-1]


def crossings(axes):
    # Diagnostic only. Only layout.txt defines which corridors actually connect.
    grid = defaultdict(list)
    hits = {}
    for key, path in axes.items():
        for x, y, d, _ in samples(*path):
            for i in range(int(x)-1, int(x)+2):
                for j in range(int(y)-1, int(y)+2):
                    for other, u, v, e in grid[i, j]:
                        if other == key:
                            continue
                        distance = math.hypot(x-u, y-v)
                        if distance < hits.get((key, other), (1.6,))[0]:
                            hits[key, other] = distance, (x+u)/2, (y+v)/2, d, e
            grid[int(x), int(y)].append((key, x, y, d))
    for key, (points, widths) in axes.items():
        xs = sorted((d if s == key else e, t if s == key else s, x, y, dist)
                    for (s, t), (dist, x, y, d, e) in hits.items() if key in (s, t))
        last = 0
        row = []
        steps = list(samples(points, widths))
        for d, other, x, y, gap in xs + [(length(points), "end", *points[-1], 0)]:
            lanes = sorted(n for u, v, e, n in steps if last <= e <= d and n)
            median = lanes[len(lanes)//2] if lanes else 0
            row.append(f"{median}>{other}@{round(x)},{round(y)}" + ("?" if gap > .75 else ""))
            last = d
        print(key, points[0], " ".join(row))


if __name__ == "__main__":
    crossings(guides())
