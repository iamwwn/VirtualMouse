using Android.Bluetooth;
using Android.Content.PM;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

[Activity(Label = "@string/settings_title", Exported = false)]
public sealed class SettingsActivity : LocalizedActivity
{
    private const int BluetoothPermissionRequest = 1;
    private const string BluetoothConnectPermission = "android.permission.BLUETOOTH_CONNECT";

    private View statusDot = null!;
    private TextView statusText = null!;
    private Button connectButton = null!;

    private RadioGroup modeGroup = null!;
    private RadioButton networkModeRadio = null!;
    private RadioButton bluetoothModeRadio = null!;

    private LinearLayout networkCard = null!;
    private EditText hostInput = null!;
    private EditText portInput = null!;
    private EditText codeInput = null!;

    private LinearLayout bluetoothCard = null!;
    private Button selectBluetoothButton = null!;
    private BluetoothDevice? selectedBluetoothDevice;
    private string savedBluetoothAddress = "";
    private string savedBluetoothName = "";

    private TextView sensitivityLabel = null!;
    private SeekBar sensitivityBar = null!;
    private RadioGroup languageGroup = null!;
    private bool initializingControls;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var outerRoot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        outerRoot.SetFitsSystemWindows(true);
        outerRoot.SetBackgroundColor(UiStyle.Background);
        SetContentView(outerRoot);

        // Top navigation bar
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(UiStyle.Dp(this, 12), UiStyle.Dp(this, 12), UiStyle.Dp(this, 16), UiStyle.Dp(this, 12));

        var backButton = new Button(this)
        {
            Text = "←",
            ContentDescription = GetString(Resource.String.back_description),
            TextSize = 18
        };
        UiStyle.StyleButton(backButton, this, UiStyle.Surface, UiStyle.TextPrimary, 10f, UiStyle.SurfaceBorder);
        backButton.Click += (_, _) => Finish();
        header.AddView(backButton, new LinearLayout.LayoutParams(UiStyle.Dp(this, 44), UiStyle.Dp(this, 40))
        {
            RightMargin = UiStyle.Dp(this, 12)
        });

        var title = new TextView(this)
        {
            Text = GetString(Resource.String.settings_title),
            TextSize = 20
        };
        title.SetTextColor(UiStyle.TextPrimary);
        title.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        header.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        outerRoot.AddView(header, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scroll = new ScrollView(this) { FillViewport = true };
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int pad = UiStyle.Dp(this, 16);
        content.SetPadding(pad, UiStyle.Dp(this, 4), pad, UiStyle.Dp(this, 24));
        scroll.AddView(content, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        outerRoot.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        initializingControls = true;

        BuildConnectionStatusCard(content);
        BuildModeCard(content);
        BuildNetworkCard(content);
        BuildBluetoothCard(content);
        BuildGeneralCard(content);

        initializingControls = false;

        RestoreSavedBluetoothDevice();
        UpdateTransportVisibility();
    }

    protected override void OnResume()
    {
        base.OnResume();
        MouseSessionManager.Instance.StateChanged += UpdateConnectionUi;
        UpdateConnectionUi();
    }

    protected override void OnPause()
    {
        MouseSessionManager.Instance.StateChanged -= UpdateConnectionUi;
        base.OnPause();
    }

    private void BuildConnectionStatusCard(LinearLayout parent)
    {
        var card = UiStyle.CreateCard(this);
        card.AddView(UiStyle.CreateSectionTitle(this, GetString(Resource.String.section_connection)!));

        var statusRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusRow.SetGravity(GravityFlags.CenterVertical);

        statusDot = new View(this);
        int dotSize = UiStyle.Dp(this, 10);
        statusRow.AddView(statusDot, new LinearLayout.LayoutParams(dotSize, dotSize)
        {
            RightMargin = UiStyle.Dp(this, 10)
        });

        statusText = UiStyle.CreateLabel(this, GetString(Resource.String.status_disconnected)!, 14, UiStyle.TextPrimary);
        statusRow.AddView(statusText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(statusRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiStyle.Dp(this, 12)
        });

        connectButton = new Button(this)
        {
            Text = GetString(Resource.String.connect),
            TextSize = 15
        };
        connectButton.Click += async (_, _) => await ToggleConnectionAsync();
        card.AddView(connectButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiStyle.Dp(this, 48)));

        parent.AddView(card, CardParams());
    }

    private void BuildModeCard(LinearLayout parent)
    {
        var card = UiStyle.CreateCard(this);
        card.AddView(UiStyle.CreateSectionTitle(this, GetString(Resource.String.connection_mode)!));

        modeGroup = new RadioGroup(this) { Orientation = Orientation.Horizontal };
        networkModeRadio = CreateRadioButton(GetString(Resource.String.mode_network)!);
        bluetoothModeRadio = CreateRadioButton(GetString(Resource.String.mode_bluetooth)!);

        modeGroup.AddView(networkModeRadio, new RadioGroup.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        modeGroup.AddView(bluetoothModeRadio, new RadioGroup.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var savedMode = AppPreferences.GetTransportMode(this);
        if (savedMode == TransportMode.Bluetooth)
            bluetoothModeRadio.Checked = true;
        else
            networkModeRadio.Checked = true;

        modeGroup.CheckedChange += (_, _) =>
        {
            if (initializingControls)
                return;
            var mode = bluetoothModeRadio.Checked ? TransportMode.Bluetooth : TransportMode.Network;
            AppPreferences.SetTransportMode(this, mode);
            UpdateTransportVisibility();
        };

        card.AddView(modeGroup, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        parent.AddView(card, CardParams());
    }

    private void BuildNetworkCard(LinearLayout parent)
    {
        networkCard = UiStyle.CreateCard(this);
        networkCard.AddView(UiStyle.CreateSectionTitle(this, GetString(Resource.String.section_network)!));

        var addressRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };

        var hostCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        hostCol.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.host_label)!, 12));
        hostInput = CreateField(Resource.String.host_hint, InputTypes.ClassPhone);
        hostInput.Text = AppPreferences.GetHost(this);
        hostCol.AddView(hostInput, FieldParams());
        addressRow.AddView(hostCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiStyle.Dp(this, 10)
        });

        var portCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        portCol.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.port_label)!, 12));
        portInput = CreateField(Resource.String.port_hint, InputTypes.ClassNumber);
        portInput.Text = AppPreferences.GetPort(this).ToString();
        portCol.AddView(portInput, FieldParams());
        addressRow.AddView(portCol, new LinearLayout.LayoutParams(UiStyle.Dp(this, 100), ViewGroup.LayoutParams.WrapContent));

        networkCard.AddView(addressRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiStyle.Dp(this, 10)
        });

        networkCard.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.code_label)!, 12));
        codeInput = CreateField(
            Resource.String.code_hint,
            InputTypes.ClassText | InputTypes.TextVariationVisiblePassword | InputTypes.TextFlagNoSuggestions);
        networkCard.AddView(codeInput, FieldParams());

        var note = UiStyle.CreateLabel(this, GetString(Resource.String.network_note)!, 12);
        note.SetPadding(0, UiStyle.Dp(this, 8), 0, 0);
        networkCard.AddView(note);

        parent.AddView(networkCard, CardParams());
    }

    private void BuildBluetoothCard(LinearLayout parent)
    {
        bluetoothCard = UiStyle.CreateCard(this);
        bluetoothCard.AddView(UiStyle.CreateSectionTitle(this, GetString(Resource.String.section_bluetooth)!));

        bluetoothCard.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.bluetooth_device_label)!, 12));

        savedBluetoothAddress = AppPreferences.GetBluetoothAddress(this);
        savedBluetoothName = AppPreferences.GetBluetoothName(this);

        selectBluetoothButton = new Button(this)
        {
            Text = FormatSavedBluetoothLabel(),
            TextSize = 14
        };
        UiStyle.StyleButton(selectBluetoothButton, this, UiStyle.ButtonEnabled, UiStyle.TextPrimary, 10f, UiStyle.SurfaceBorder);
        selectBluetoothButton.Click += (_, _) => SelectBluetoothDevice();
        bluetoothCard.AddView(selectBluetoothButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiStyle.Dp(this, 48))
        {
            TopMargin = UiStyle.Dp(this, 6)
        });

        var note = UiStyle.CreateLabel(this, GetString(Resource.String.bluetooth_note)!, 12);
        note.SetPadding(0, UiStyle.Dp(this, 8), 0, 0);
        bluetoothCard.AddView(note);

        parent.AddView(bluetoothCard, CardParams());
    }

    private void BuildGeneralCard(LinearLayout parent)
    {
        var card = UiStyle.CreateCard(this);
        card.AddView(UiStyle.CreateSectionTitle(this, GetString(Resource.String.section_general)!));

        int savedSensitivity = AppPreferences.GetSensitivityProgress(this);
        sensitivityLabel = UiStyle.CreateLabel(this, FormatSensitivityText(savedSensitivity), 13, UiStyle.TextPrimary);
        card.AddView(sensitivityLabel);

        sensitivityBar = new SeekBar(this)
        {
            Max = ConnectionValidator.MaxSensitivityProgress,
            Progress = savedSensitivity
        };
        sensitivityBar.ProgressChanged += (_, e) =>
        {
            sensitivityLabel.Text = FormatSensitivityText(e.Progress);
            if (e.FromUser)
                AppPreferences.SetSensitivityProgress(this, e.Progress);
        };
        card.AddView(sensitivityBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiStyle.Dp(this, 40))
        {
            BottomMargin = UiStyle.Dp(this, 12)
        });

        card.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.handedness_label)!, 13, UiStyle.TextPrimary));

        var handednessGroup = new RadioGroup(this) { Orientation = Orientation.Vertical };
        var rightHandRadio = CreateRadioButton(GetString(Resource.String.handedness_right)!);
        var leftHandRadio = CreateRadioButton(GetString(Resource.String.handedness_left)!);
        handednessGroup.AddView(rightHandRadio);
        handednessGroup.AddView(leftHandRadio);

        if (AppPreferences.GetHandedness(this) == Handedness.Left)
            leftHandRadio.Checked = true;
        else
            rightHandRadio.Checked = true;

        handednessGroup.CheckedChange += (_, _) =>
        {
            if (initializingControls)
                return;
            var chosen = leftHandRadio.Checked ? Handedness.Left : Handedness.Right;
            AppPreferences.SetHandedness(this, chosen);
        };

        card.AddView(handednessGroup, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiStyle.Dp(this, 4),
            BottomMargin = UiStyle.Dp(this, 12)
        });

        card.AddView(UiStyle.CreateLabel(this, GetString(Resource.String.language_label)!, 13, UiStyle.TextPrimary));

        languageGroup = new RadioGroup(this) { Orientation = Orientation.Vertical };
        var langSystem = CreateRadioButton(GetString(Resource.String.language_system)!);
        var langZh = CreateRadioButton(GetString(Resource.String.language_zh)!);
        var langEn = CreateRadioButton(GetString(Resource.String.language_en)!);

        languageGroup.AddView(langSystem);
        languageGroup.AddView(langZh);
        languageGroup.AddView(langEn);

        string currentLang = AppPreferences.GetLanguage(this);
        switch (currentLang)
        {
            case AppPreferences.LanguageChinese:
                langZh.Checked = true;
                break;
            case AppPreferences.LanguageEnglish:
                langEn.Checked = true;
                break;
            default:
                langSystem.Checked = true;
                break;
        }

        languageGroup.CheckedChange += (_, _) =>
        {
            if (initializingControls)
                return;
            string chosen = langZh.Checked ? AppPreferences.LanguageChinese
                : langEn.Checked ? AppPreferences.LanguageEnglish
                : AppPreferences.LanguageSystem;
            if (!string.Equals(chosen, AppPreferences.GetLanguage(this), StringComparison.Ordinal))
            {
                AppPreferences.SetLanguage(this, chosen);
                RecreateWithSessionPreserved();
            }
        };

        card.AddView(languageGroup, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiStyle.Dp(this, 4)
        });

        parent.AddView(card, CardParams());
    }

    private void UpdateTransportVisibility()
    {
        bool isBluetooth = bluetoothModeRadio.Checked;
        networkCard.Visibility = isBluetooth ? ViewStates.Gone : ViewStates.Visible;
        bluetoothCard.Visibility = isBluetooth ? ViewStates.Visible : ViewStates.Gone;
    }

    private void UpdateConnectionUi()
    {
        var session = MouseSessionManager.Instance;
        bool isBusy = session.State != ConnectionState.Disconnected;

        statusDot.Background = UiStyle.Circle(session.State switch
        {
            ConnectionState.Connected => UiStyle.Accent,
            ConnectionState.Connecting => UiStyle.Warning,
            _ => session.LastDisconnectReason == DisconnectReason.Error ? UiStyle.Danger : UiStyle.TextSecondary
        });
        statusText.Text = session.FormatStatus(this, includeHintWhenDisconnected: false);

        connectButton.Text = GetString(isBusy ? Resource.String.disconnect : Resource.String.connect);
        UiStyle.StyleButton(
            connectButton,
            this,
            isBusy ? UiStyle.Danger : UiStyle.Accent,
            UiStyle.TextPrimary,
            12f);

        bool editable = !isBusy;
        networkModeRadio.Enabled = editable;
        bluetoothModeRadio.Enabled = editable;
        hostInput.Enabled = editable;
        portInput.Enabled = editable;
        codeInput.Enabled = editable;
        selectBluetoothButton.Enabled = editable;
    }

    private async Task ToggleConnectionAsync()
    {
        var session = MouseSessionManager.Instance;
        if (session.State != ConnectionState.Disconnected)
        {
            session.Disconnect(DisconnectReason.Manual);
            return;
        }

        HideKeyboard();

        if (bluetoothModeRadio.Checked)
        {
            if (selectedBluetoothDevice is null)
            {
                RestoreSavedBluetoothDevice();
            }

            if (selectedBluetoothDevice is null)
            {
                statusText.Text = GetString(Resource.String.bluetooth_select_required);
                SelectBluetoothDevice();
                return;
            }

            string name = selectedBluetoothDevice.Name ?? savedBluetoothName;
            if (string.IsNullOrWhiteSpace(name))
                name = selectedBluetoothDevice.Address ?? "Bluetooth";

            bool connected = await session.ConnectBluetoothAsync(selectedBluetoothDevice, name);
            if (connected && !IsFinishing)
                Finish();
            return;
        }

        if (!ConnectionValidator.TryParseNetworkEndpoint(hostInput.Text, portInput.Text, out var ip, out int tcpPort))
        {
            statusText.Text = GetString(Resource.String.invalid_address);
            return;
        }

        if (!ConnectionValidator.TryNormalizePairingCode(codeInput.Text, out string pairingCode))
        {
            statusText.Text = GetString(Resource.String.invalid_code);
            return;
        }

        AppPreferences.SaveNetworkEndpoint(this, ip!.ToString(), tcpPort);
        bool ok = await session.ConnectNetworkAsync(ip, tcpPort, pairingCode);
        if (ok && !IsFinishing)
            Finish();
    }

    private void RestoreSavedBluetoothDevice()
    {
        if (string.IsNullOrWhiteSpace(savedBluetoothAddress))
            return;
        if (OperatingSystem.IsAndroidVersionAtLeast(31)
            && CheckSelfPermission(BluetoothConnectPermission) != Permission.Granted)
        {
            return;
        }

        try
        {
            var adapter = (GetSystemService(BluetoothService) as BluetoothManager)?.Adapter;
            selectedBluetoothDevice = adapter?.BondedDevices?
                .FirstOrDefault(d => string.Equals(d.Address, savedBluetoothAddress, StringComparison.OrdinalIgnoreCase));
        }
        catch (Java.Lang.SecurityException)
        {
            selectedBluetoothDevice = null;
        }
    }

    private void SelectBluetoothDevice()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31)
            && CheckSelfPermission(BluetoothConnectPermission) != Permission.Granted)
        {
            RequestPermissions([BluetoothConnectPermission], BluetoothPermissionRequest);
            return;
        }

        try
        {
            var adapter = (GetSystemService(BluetoothService) as BluetoothManager)?.Adapter;
            if (adapter is null || !adapter.IsEnabled)
            {
                statusText.Text = GetString(Resource.String.bluetooth_disabled);
                return;
            }

            var devices = adapter.BondedDevices?
                .Where(device => device.Type != BluetoothDeviceType.Le)
                .Select(device => (
                    Device: device,
                    Name: device.Name ?? "Bluetooth",
                    Label: $"{device.Name ?? "Bluetooth"} ({device.Address})"))
                .OrderBy(item => item.Label, StringComparer.CurrentCulture)
                .ToArray() ?? [];

            if (devices.Length == 0)
            {
                statusText.Text = GetString(Resource.String.bluetooth_no_devices);
                return;
            }

            new AlertDialog.Builder(this)
                .SetTitle(Resource.String.bluetooth_select)!
                .SetItems(devices.Select(item => item.Label).ToArray(), (_, e) =>
                {
                    var picked = devices[e.Which];
                    selectedBluetoothDevice = picked.Device;
                    savedBluetoothAddress = picked.Device.Address ?? "";
                    savedBluetoothName = picked.Name;
                    AppPreferences.SaveBluetoothDevice(this, savedBluetoothAddress, savedBluetoothName);
                    selectBluetoothButton.Text = picked.Label;
                })!
                .Show();
        }
        catch (Java.Lang.SecurityException ex)
        {
            global::Android.Util.Log.Warn("VirtualMouse", ex.ToString());
            statusText.Text = GetString(Resource.String.bluetooth_permission);
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != BluetoothPermissionRequest)
            return;

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
            SelectBluetoothDevice();
        else
            statusText.Text = GetString(Resource.String.bluetooth_permission);
    }

    private string FormatSavedBluetoothLabel()
    {
        if (string.IsNullOrWhiteSpace(savedBluetoothAddress))
            return GetString(Resource.String.bluetooth_select)!;
        string name = string.IsNullOrWhiteSpace(savedBluetoothName) ? "Bluetooth" : savedBluetoothName;
        return $"{name} ({savedBluetoothAddress})";
    }

    private string FormatSensitivityText(int progress)
    {
        float value = ConnectionValidator.ProgressToSensitivity(progress);
        return GetString(Resource.String.sensitivity_label, new Java.Lang.String(value.ToString("0.0")))!;
    }

    private void HideKeyboard()
    {
        if (GetSystemService(InputMethodService) is InputMethodManager keyboard)
            keyboard.HideSoftInputFromWindow(connectButton.WindowToken, HideSoftInputFlags.None);
        codeInput.ClearFocus();
    }

    private RadioButton CreateRadioButton(string text)
    {
        var rb = new RadioButton(this)
        {
            Text = text,
            TextSize = 14
        };
        rb.SetTextColor(UiStyle.TextPrimary);
        return rb;
    }

    private EditText CreateField(int hintResId, InputTypes inputType)
    {
        var field = new EditText(this)
        {
            Hint = GetString(hintResId),
            TextSize = 14,
            InputType = inputType
        };
        field.SetSingleLine(true);
        field.SetTextColor(UiStyle.TextPrimary);
        field.SetHintTextColor(UiStyle.TextSecondary);
        field.Background = UiStyle.RoundedRect(this, UiStyle.Background, 10f, UiStyle.SurfaceBorder);
        int padH = UiStyle.Dp(this, 12);
        int padV = UiStyle.Dp(this, 10);
        field.SetPadding(padH, padV, padH, padV);
        return field;
    }

    private LinearLayout.LayoutParams CardParams() =>
        new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiStyle.Dp(this, 14)
        };

    private LinearLayout.LayoutParams FieldParams() =>
        new(ViewGroup.LayoutParams.MatchParent, UiStyle.Dp(this, 46))
        {
            TopMargin = UiStyle.Dp(this, 6)
        };
}
