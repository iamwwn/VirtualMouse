using Android.Content;
using Android.Graphics;
using Android.Views;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

internal sealed class TouchpadView : View
{
    private readonly TouchGestureTracker tracker = new();
    private readonly Paint fillPaint = new(PaintFlags.AntiAlias);
    private readonly Paint strokePaint = new(PaintFlags.AntiAlias);
    private readonly Paint textPaint = new(PaintFlags.AntiAlias);
    private readonly float density;
    private bool active;

    public TouchpadView(Context context) : base(context)
    {
        density = Resources?.DisplayMetrics?.Density ?? 1f;
        Focusable = true;
        ContentDescription = context.GetString(Resource.String.pad_content_description);

        strokePaint.SetStyle(Paint.Style.Stroke);
        textPaint.TextAlign = Paint.Align.Center;
        textPaint.TextSize = 13 * density;

        tracker.Recognized += gesture =>
            Gesture?.Invoke(gesture with
            {
                Dx = gesture.Dx * Sensitivity,
                Dy = gesture.Dy * Sensitivity
            });
    }

    public event Action<Gesture>? Gesture;
    public event Action? TouchEnded;
    public float Sensitivity { get; set; } =
        ConnectionValidator.ProgressToSensitivity(ConnectionValidator.DefaultSensitivityProgress);

    public bool TapsEnabled
    {
        get => tracker.TapsEnabled;
        set
        {
            if (tracker.TapsEnabled == value)
                return;
            tracker.TapsEnabled = value;
            tracker.Cancel();
        }
    }

    public bool Active
    {
        get => active;
        set
        {
            if (active == value)
                return;
            active = value;
            tracker.Cancel();
            Invalidate();
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !active)
            return false;

        int index = e.ActionIndex;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                tracker.Cancel();
                Parent?.RequestDisallowInterceptTouchEvent(true);
                goto case MotionEventActions.PointerDown;
            case MotionEventActions.PointerDown:
                tracker.Down(e.GetPointerId(index),
                    e.GetX(index) / density, e.GetY(index) / density, e.EventTime);
                UpdatePointers(e);
                break;
            case MotionEventActions.Move:
                UpdatePointers(e);
                break;
            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
                UpdatePointers(e);
                tracker.Up(e.GetPointerId(index),
                    e.GetX(index) / density, e.GetY(index) / density, e.EventTime);
                if (e.ActionMasked == MotionEventActions.Up)
                {
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    TouchEnded?.Invoke();
                    PerformClick();
                }
                break;
            case MotionEventActions.Cancel:
                tracker.Cancel();
                Parent?.RequestDisallowInterceptTouchEvent(false);
                TouchEnded?.Invoke();
                break;
        }
        return true;
    }

    public override bool PerformClick()
    {
        base.PerformClick();
        return true;
    }

    private void UpdatePointers(MotionEvent e)
    {
        for (int i = 0; i < e.PointerCount; i++)
            tracker.Move(e.GetPointerId(i), e.GetX(i) / density, e.GetY(i) / density);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float radius = 18 * density;
        float inset = density;

        fillPaint.Color = active ? Color.Rgb(22, 46, 64) : UiStyle.Surface;
        canvas.DrawRoundRect(inset, inset, Width - inset, Height - inset, radius, radius, fillPaint);

        strokePaint.Color = active ? UiStyle.Accent : UiStyle.SurfaceBorder;
        strokePaint.StrokeWidth = (active ? 1.5f : 1f) * density;
        canvas.DrawRoundRect(inset, inset, Width - inset, Height - inset, radius, radius, strokePaint);

        float cx = Width / 2f;
        float cy = Height / 2f;
        strokePaint.Color = active ? Color.Rgb(94, 234, 212) : UiStyle.TextSecondary;
        strokePaint.StrokeWidth = 2 * density;
        float cross = 16 * density;
        canvas.DrawLine(cx - cross, cy, cx + cross, cy, strokePaint);
        canvas.DrawLine(cx, cy - cross, cx, cy + cross, strokePaint);

        textPaint.Color = active ? Color.Rgb(153, 246, 228) : UiStyle.TextSecondary;
        string hint = Context!.GetString(active
            ? Resource.String.pad_ready
            : Resource.String.pad_disabled)!;
        canvas.DrawText(hint, cx, cy + 44 * density, textPaint);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            fillPaint.Dispose();
            strokePaint.Dispose();
            textPaint.Dispose();
        }
        base.Dispose(disposing);
    }
}
