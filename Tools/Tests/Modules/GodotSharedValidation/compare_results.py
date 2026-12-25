"""Compare shared NUnit results to the same fixtures in an unmodified Unity run."""

import argparse
from collections import Counter, defaultdict
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

DEFAULT_REPORT = Path(__file__).resolve().parent / ".godot/validation/results.xml"
# Unity's runner serializes the type of the last array argument. NUnit 4 lists its elements.
ARRAY = re.compile(r"(?<=[(,])(?:[\w.+]+\[\]|\[[^\[\]]*\])(?=\)$)")


def read_results(path):
    """Retain repeated parameterized cases and reject empty or partial reports."""
    report = ET.parse(path).getroot()
    cases = list(report.iter("test-case"))
    if not cases or len(cases) != int(report.get("total", len(cases))):
        raise ValueError(f"Missing results in {path}")
    if not all(test.get("fullname") and test.get("result") for test in cases):
        raise ValueError(f"Incomplete case in {path}")
    return cases


def compare(actual, reference):
    """Report shared failures and fail on new errors or ambiguous parameter groups."""
    grouped = defaultdict(list)
    for test in reference:
        grouped[ARRAY.sub("[]", test.get("fullname"))].append(test)
    counts = Counter()
    arrays = Counter()
    for test in actual:
        name = test.get("fullname")
        key = ARRAY.sub("[]", name)
        related = grouped.get(key, [])
        state = test.get("result")
        if key != name or len(related) > 1:
            arrays[key] += 1
        if not related:
            if state == "Passed":
                counts["extra passes"] += 1
            else:
                counts["new failures"] += 1
                print(f"NEW {state} {name}")
        elif state == "Passed":
            if all(item.get("result") == "Failed" for item in related):
                counts["now passing"] += 1
            else:
                counts["passing"] += 1
        elif state == "Failed" and len(related) == 1 and name == related[0].get("fullname") and related[0].get("result") == state:
            counts["failing in both"] += 1
            print(f"BOTH FAILED {name}")
        else:
            counts["new failures"] += 1
            print(f"CHECK {state} {name}")
    for key, size in arrays.items():
        if key in grouped and size != len(grouped[key]):
            print(f"CASE COUNT {key} Godot {size} Unity {len(grouped[key])}")
            counts["different group sizes"] += 1
    print(f"Godot {len(actual)} tests, Unity reference {len(reference)} tests")
    print(", ".join(f"{key} {value}" for key, value in sorted(counts.items())))
    if counts["extra passes"] == len(actual):
        raise ValueError("No shared cases in the supplied reports")
    return bool(counts["new failures"] or counts["different group sizes"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path, nargs="+", help="Original Unity NUnit XML reports")
    parser.add_argument("--report", type=Path, default=DEFAULT_REPORT, help="Godot NUnit XML report")
    args = parser.parse_args()
    try:
        reference = [test for path in args.reference for test in read_results(path)]
        return int(compare(read_results(args.report), reference))
    except (OSError, ValueError, ET.ParseError) as error:
        print(error, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
