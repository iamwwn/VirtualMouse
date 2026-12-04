namespace VirtualMouse.Core;

public enum GestureKind { Move, LeftClick, DoubleClick }

public readonly record struct Gesture(GestureKind Kind, float Dx = 0, float Dy = 0);

public sealed class TouchGestureTracker(float touchSlop = 8, long tapTimeoutMs = 300)
{
    private sealed class Pointer(float x, float y)
    {
        public readonly float StartX = x;
        public readonly float StartY = y;
        public float LastX = x;
        public float LastY = y;
    }

    private readonly Dictionary<int, Pointer> pointers = [];
    private int peakPointers;
    private long startedAt;
    private bool moved;

    public event Action<Gesture>? Recognized;
    public bool TapsEnabled { get; set; } = true;

    public void Down(int id, float x, float y, long timeMs)
    {
        if (pointers.Count == 0)
        {
            peakPointers = 0;
            moved = false;
            startedAt = timeMs;
        }
        pointers.Add(id, new Pointer(x, y));
        peakPointers = Math.Max(peakPointers, pointers.Count);
    }

    public void Move(int id, float x, float y)
    {
        if (!pointers.TryGetValue(id, out var pointer))
            return;

        float fromStartX = x - pointer.StartX;
        float fromStartY = y - pointer.StartY;
        bool wasMoved = moved;
        if (fromStartX * fromStartX + fromStartY * fromStartY > touchSlop * touchSlop)
            moved = true;

        if (moved && peakPointers == 1)
        {
            float dx = wasMoved ? x - pointer.LastX : fromStartX;
            float dy = wasMoved ? y - pointer.LastY : fromStartY;
            if (dx != 0 || dy != 0)
                Recognized?.Invoke(new Gesture(GestureKind.Move, dx, dy));
        }
        pointer.LastX = x;
        pointer.LastY = y;
    }

    public void Up(int id, float x, float y, long timeMs)
    {
        if (!pointers.ContainsKey(id))
            return;
        Move(id, x, y);
        pointers.Remove(id);
        if (pointers.Count != 0)
            return;

        if (TapsEnabled && !moved && timeMs - startedAt <= tapTimeoutMs)
        {
            GestureKind? click = peakPointers switch
            {
                1 => GestureKind.LeftClick,
                2 => GestureKind.DoubleClick,
                _ => null
            };
            if (click is { } kind)
                Recognized?.Invoke(new Gesture(kind));
        }
    }

    public void Cancel()
    {
        pointers.Clear();
        peakPointers = 0;
        moved = false;
    }
}
