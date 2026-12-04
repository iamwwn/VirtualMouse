using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true)]
public sealed class MainActivity : LocalizedActivity
{
    private View statusDot = null!;
    private TextView statusText = null!;
    private Button settingsButton = null!;
    private TouchpadView touchpad = null!;
    private LinearLayout bottomRow = null!;
    private LinearLayout buttonColumn = null!;
    private View buttonSpacer = null!;
    private Button leftButton = null!;
    private Button rightButton = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetFitsSystemWindows(true);
        int hPad = UiStyle.Dp(this, 16);
        int vPad = UiStyle.Dp(this, 12);
        root.SetPadding(hPad, vPad, hPad, vPad);
        root.SetBackgroundColor(UiStyle.Background);
        SetContentView(root);

        // 1. Top bar: current connection status + Settings entry
        var topBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.Background = UiStyle.RoundedRect(this, UiStyle.Surface, 12f, UiStyle.SurfaceBorder);
        int barPadH = UiStyle.Dp(this, 14);
        int barPadV = UiStyle.Dp(this, 10);
        topBar.SetPadding(barPadH, barPadV, UiStyle.Dp(this, 10), barPadV);

        statusDot = new View(this);
        int dotSize = UiStyle.Dp(this, 10);
        topBar.AddView(statusDot, new LinearLayout.LayoutParams(dotSize, dotSize)
        {
            RightMargin = UiStyle.Dp(this, 10)
        });

        statusText = new TextView(this)
        {
            TextSize = 14,
            Ellipsize = TextUtils.TruncateAt.End
        };
        statusText.SetSingleLine(true);
        statusText.SetTextColor(UiStyle.TextPrimary);
        statusText.Click += (_, _) => OpenSettings();
        topBar.AddView(statusText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiStyle.Dp(this, 10)
        });

        settingsButton = new Button(this)
        {
            Text = GetString(Resource.String.settings_button),
            TextSize = 13
        };
        UiStyle.StyleButton(settingsButton, this, UiStyle.ButtonEnabled, UiStyle.TextPrimary, 10f);
        settingsButton.SetPadding(UiStyle.Dp(this, 14), 0, UiStyle.Dp(this, 14), 0);
        settingsButton.Click += (_, _) => OpenSettings();
        topBar.AddView(settingsButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiStyle.Dp(this, 36)));

        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 2. Touchpad area (occupies primary screen space)
        touchpad = new TouchpadView(this);
        touchpad.Gesture += gesture => MouseSessionManager.Instance.SendGesture(gesture);
        touchpad.TouchEnded += () => MouseSessionManager.Instance.ReleaseLeftHold();
        root.AddView(touchpad, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f)
        {
            TopMargin = UiStyle.Dp(this, 12),
            BottomMargin = UiStyle.Dp(this, 12)
        });

        // 3. Mouse buttons area: stacked Left & Right buttons aligned bottom-left (Right-handed)
        //    or bottom-right (Left-handed)
        bottomRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttonColumn = new LinearLayout(this) { Orientation = Orientation.Vertical };
        buttonSpacer = new View(this);

        int btnHeight = UiStyle.Dp(this, 82);

        leftButton = new Button(this)
        {
            TextSize = 18
        };
        leftButton.Click += (_, _) => MouseSessionManager.Instance.ToggleLeftHold();
        buttonColumn.AddView(leftButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, btnHeight)
        {
            BottomMargin = UiStyle.Dp(this, 12)
        });

        rightButton = new Button(this)
        {
            Text = GetString(Resource.String.right_button),
            ContentDescription = GetString(Resource.String.right_button_description),
            TextSize = 18
        };
        rightButton.Click += (_, _) => MouseSessionManager.Instance.ClickRight();
        buttonColumn.AddView(rightButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, btnHeight));

        ApplyHandednessLayout(AppPreferences.GetHandedness(this));

        root.AddView(bottomRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    protected override void OnResume()
    {
        base.OnResume();
        touchpad.Sensitivity = ConnectionValidator.ProgressToSensitivity(
            AppPreferences.GetSensitivityProgress(this));
        ApplyHandednessLayout(AppPreferences.GetHandedness(this));
        MouseSessionManager.Instance.StateChanged += UpdateUi;
        UpdateUi();
    }

    private void ApplyHandednessLayout(Handedness handedness)
    {
        bottomRow.RemoveAllViews();
        var colParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 0.56f);
        var spacerParams = new LinearLayout.LayoutParams(0, 1, 0.44f);

        if (handedness == Handedness.Left)
        {
            bottomRow.AddView(buttonSpacer, spacerParams);
            bottomRow.AddView(buttonColumn, colParams);
        }
        else
        {
            bottomRow.AddView(buttonColumn, colParams);
            bottomRow.AddView(buttonSpacer, spacerParams);
        }
    }

    protected override void OnPause()
    {
        MouseSessionManager.Instance.StateChanged -= UpdateUi;
        MouseSessionManager.Instance.ReleaseLeftHold();
        base.OnPause();
    }

    private void OpenSettings()
    {
        StartActivity(new Intent(this, typeof(SettingsActivity)));
    }

    private void UpdateUi()
    {
        var session = MouseSessionManager.Instance;
        bool connected = session.State == ConnectionState.Connected;
        bool held = connected && session.LeftHeld;

        statusDot.Background = UiStyle.Circle(session.State switch
        {
            ConnectionState.Connected => UiStyle.Accent,
            ConnectionState.Connecting => UiStyle.Warning,
            _ => session.LastDisconnectReason == DisconnectReason.Error ? UiStyle.Danger : UiStyle.TextSecondary
        });
        statusText.Text = session.FormatStatus(this, includeHintWhenDisconnected: true);

        touchpad.Active = connected;
        touchpad.TapsEnabled = !held;

        leftButton.Enabled = connected;
        leftButton.Text = GetString(held ? Resource.String.left_button_held : Resource.String.left_button);
        leftButton.ContentDescription = GetString(held
            ? Resource.String.left_button_held_description
            : Resource.String.left_button_description);
        UiStyle.StyleButton(
            leftButton,
            this,
            !connected ? UiStyle.ButtonDisabled : held ? UiStyle.AccentDark : UiStyle.ButtonEnabled,
            connected ? UiStyle.TextPrimary : UiStyle.TextSecondary,
            14f,
            held ? UiStyle.Accent : UiStyle.SurfaceBorder);

        rightButton.Enabled = connected;
        UiStyle.StyleButton(
            rightButton,
            this,
            connected ? UiStyle.ButtonEnabled : UiStyle.ButtonDisabled,
            connected ? UiStyle.TextPrimary : UiStyle.TextSecondary,
            14f,
            UiStyle.SurfaceBorder);

        if (connected)
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        else
            Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
    }
}
