"""Compare cold physical runs. Usage: python tools/traffic/compare.py .godot/study R0-r1 R1-r1 54"""
import gzip
import json
import math
import sys
from pathlib import Path


def load(root, name):
    with gzip.open(root / (name + ".gz")) as stream:
        return json.load(stream)


def compare(root, reference, candidate, bins):
    a, b = [load(root, key) for key in (reference, candidate)]
    meta = [json.loads((root / (key + ".json")).read_text()) for key in (reference, candidate)]
    if (meta[0]["hash"] != meta[1]["hash"] or not 1 <= bins <= min(m["bins"] for m in meta)
            or a["Demand"] != b["Demand"] or len(a["Arrivals"]) != len(b["Arrivals"])):
        raise ValueError("Incompatible scenarios or horizon")
    count = len(a["Storage"])
    # Fix ranking from static outbound assignment before looking at physical runs.
    major = sorted(range(count), key=lambda i: (-a["Demand"][i], i))[:math.ceil(count / 10)]
    cols = [link * 144 + t for link in major for t in range(bins)]
    def error(field, indexes):
        base = sum(a[field][i] for i in indexes)
        absolute = sum(abs(a[field][i] - b[field][i]) for i in indexes)
        return round(100 * absolute / base, 4) if base else None

    def summary(data, info):
        dest = [sum(data["Arrivals"][j:j+bins]) for j in range(0, len(data["Arrivals"]), 144)]
        return dict(arrivals=sum(dest), road=info["EndRoad"][bins-1], queue=info["EndQueue"][bins-1],
                    peak=max(info["PeakQueue"][:bins]), wall=info["wall"][bins-1],
                    physics=sum(info["physics"][:bins]), slow=max(info["physics"][:bins]),
                    **{k: sum(t[k] for t in info["Bins"][:bins]) for k in info["Total"]})

    def congestion(d, link):
        stock = d["End"][link*144:link*144+bins]
        hit = [i for i, n in enumerate(stock) if d["Storage"][link] and n >= 0.5*d["Storage"][link]]
        return (hit[0], hit[-1]) if hit else None

    def cumulative_gap(field):
        return sum(abs(sum(a[field][j:j+bins])-sum(b[field][j:j+bins]))
                   for j in range(0, count*144, 144))

    shifts = []
    missing = []
    peaks = []
    queue_peaks = []
    for link in major:
        left, right = congestion(a, link), congestion(b, link)
        if left and right:
            shifts.append((max(abs(x-y) for x, y in zip(left, right)), link))
        elif left or right:
            missing.append(link)
        p, q = (max(d["End"][link*144:link*144+bins]) for d in (a, b))
        if p >= 5:
            peaks.append((abs(q-p)/p*100, link, q-p))
        p, q = (max(d["Queue"][link*144:link*144+bins]) for d in (a, b))
        if p >= 5:
            queue_peaks.append((abs(q-p)/p*100, link, q-p))
    keys = range(0, len(a["Arrivals"]), 144)
    dest_gap = [abs(sum(a["Arrivals"][j:j+bins])-sum(b["Arrivals"][j:j+bins])) for j in keys]
    worst = sorted(((abs(a["Out"][i]-b["Out"][i]), i//144, i%144) for i in cols), reverse=True)[:5]
    return dict(reference=reference, candidate=candidate, bins=bins, ref=summary(a, meta[0]),
                run=summary(b, meta[1]), major=len(major), flow=error("Out", cols),
                entry=error("In", cols), occupancy=error("Time", cols), end=error("End", cols),
                admittedL1=cumulative_gap("In"), dischargedL1=cumulative_gap("Out"),
                queuePeakWorst=max(queue_peaks, default=None), queuePeakCount=len(queue_peaks),
                queuePeakMiss=sum(p[0]>10 for p in queue_peaks),
                queue=error("Queue", cols), destinationL1=sum(dest_gap), destinationMax=max(dest_gap),
                arrivalBins=error("Arrivals", [j+t for j in keys for t in range(bins)]),
                worst=worst, peakWorst=max(peaks, default=None), peakMiss=sum(p[0]>10 for p in peaks),
                maxShift=max(shifts, default=None), shiftsOverOne=sum(s[0]>1 for s in shifts),
                unmatched=missing, peakCount=len(peaks), largestShifts=sorted(shifts, reverse=True)[:5])


if __name__ == "__main__":
    print(json.dumps(compare(Path(sys.argv[1]), sys.argv[2], sys.argv[3], int(sys.argv[4])), indent=2))
