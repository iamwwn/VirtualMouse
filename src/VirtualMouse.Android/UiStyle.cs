using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;

namespace VirtualMouse.Android;

internal static class UiStyle
{
    public static readonly Color Background = Color.Rgb(15, 23, 42);       // Slate 900
    public static readonly Color Surface = Color.Rgb(30, 41, 59);          // Slate 800
    public static readonly Color SurfaceBorder = Color.Rgb(51, 65, 85);    // Slate 700
    public static readonly Color TextPrimary = Color.Rgb(241, 245, 249);   // Slate 100
    public static readonly Color TextSecondary = Color.Rgb(148, 163, 184); // Slate 400
    public static readonly Color Accent = Color.Rgb(20, 184, 166);         // Teal 500
    public static readonly Color AccentDark = Color.Rgb(15, 118, 110);     // Teal 700
    public static readonly Color Danger = Color.Rgb(220, 38, 38);          // Red 600
    public static readonly Color Warning = Color.Rgb(245, 158, 11);        // Amber 500
    public static readonly Color ButtonEnabled = Color.Rgb(51, 65, 85);    // Slate 700
    public static readonly Color ButtonDisabled = Color.Rgb(30, 41, 59);   // Slate 800

    public static int Dp(Context context, float value) =>
        (int)(value * (context.Resources?.DisplayMetrics?.Density ?? 1f));

    public static GradientDrawable RoundedRect(Context context, Color fill, float radiusDp, Color? stroke = null, float strokeDp = 1f)
    {
        var drawable = new GradientDrawable();
        drawable.SetShape(ShapeType.Rectangle);
        drawable.SetCornerRadius(Dp(context, radiusDp));
        drawable.SetColor(fill.ToArgb());
        if (stroke is { } s)
            drawable.SetStroke(Math.Max(1, Dp(context, strokeDp)), s);
        return drawable;
    }

    public static GradientDrawable Circle(Color fill)
    {
        var drawable = new GradientDrawable();
        drawable.SetShape(ShapeType.Oval);
        drawable.SetColor(fill.ToArgb());
        return drawable;
    }

    public static void StyleButton(Button button, Context context, Color fill, Color textColor, float radiusDp = 12f, Color? stroke = null)
    {
        button.Background = RoundedRect(context, fill, radiusDp, stroke);
        button.SetTextColor(textColor);
        button.SetAllCaps(false);
    }

    public static LinearLayout CreateCard(Context context)
    {
        var card = new LinearLayout(context) { Orientation = Orientation.Vertical };
        card.Background = RoundedRect(context, Surface, 14f, SurfaceBorder);
        int pad = Dp(context, 16);
        card.SetPadding(pad, pad, pad, pad);
        return card;
    }

    public static TextView CreateSectionTitle(Context context, string text)
    {
        var view = new TextView(context)
        {
            Text = text,
            TextSize = 15
        };
        view.SetTextColor(TextPrimary);
        view.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        view.SetPadding(0, 0, 0, Dp(context, 10));
        return view;
    }

    public static TextView CreateLabel(Context context, string text, float sizeSp = 13, Color? color = null)
    {
        var view = new TextView(context)
        {
            Text = text,
            TextSize = sizeSp
        };
        view.SetTextColor(color ?? TextSecondary);
        return view;
    }
}
