using WidgetDesk;
using WidgetDesk.Interop;

static Native.RECT Rect(int x, int y, int w, int h) =>
    new() { Left = x, Top = y, Right = x + w, Bottom = y + h };

var failures = 0;

void Check(string name, (int X, int Y) actual, (int X, int Y) expected)
{
    var ok = actual == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}: got {actual}, expected {expected}");
}

var work = Rect(0, 0, 1920, 1040);
var weather = Rect(1128, 24, 272, 160);
var threshold = 12;
var gap = 12;
var margin = 16;

// 1. Left edges 5px apart -> align to the other widget's left edge.
var dragged = Rect(1133, 300, 272, 160);
Check("align left edge (5px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (1128, 300));

// 2. Top edges 7px apart -> align vertically.
dragged = Rect(400, 31, 272, 160);
Check("align top edge (7px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (400, 24));

// 3. Centre alignment (weather centre 1264, dragged centre 1257).
dragged = Rect(1121, 500, 272, 160);
Check("align horizontal centres (7px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (1128, 500));

// 4. Side-by-side with the standard 12px gap (widget to the right of weather).
dragged = Rect(1409, 24, 272, 160); // 3px off 1400 + 12
Check("side-by-side to the right (3px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (1412, 24));

// 4b. Widget to the left of weather: right edge 3px off 1128 - 12.
dragged = Rect(847, 24, 272, 160);
Check("side-by-side to the left (3px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (844, 24));

// 5. Outside the threshold -> untouched.
dragged = Rect(1180, 300, 272, 160);
Check("no snap beyond threshold",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (1180, 300));

// 6. Screen edge snap (right edge 5px from the 1920 work area edge).
dragged = Rect(1633, 400, 272, 160); // right = 1905, inset 16 => 1904 target
Check("work-area right edge",
    Snapping.Snap(dragged, Array.Empty<Native.RECT>(), work, gap, margin, threshold),
    (1632, 400));

// 7. Stacked with a gap below the weather widget (top 5px off 196).
dragged = Rect(1128, 201, 272, 160);
Check("stacked gap below (5px off)",
    Snapping.Snap(dragged, new[] { weather }, work, gap, margin, threshold),
    (1128, 196));

Console.WriteLine(failures == 0 ? "\nAll snap checks passed." : $"\n{failures} check(s) failed.");
return failures == 0 ? 0 : 1;
