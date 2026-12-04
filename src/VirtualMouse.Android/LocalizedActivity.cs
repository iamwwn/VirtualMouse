using Android.Content;

namespace VirtualMouse.Android;

public abstract class LocalizedActivity : Activity
{
    private string appliedLanguage = AppPreferences.LanguageSystem;

    protected override void AttachBaseContext(Context? @base)
    {
        if (@base is not null)
        {
            appliedLanguage = AppPreferences.GetLanguage(@base);
            base.AttachBaseContext(LocaleHelper.Wrap(@base, appliedLanguage));
            return;
        }
        base.AttachBaseContext(@base);
    }

    protected override void OnStart()
    {
        base.OnStart();
        MouseSessionManager.Instance.OnActivityStarted();
    }

    protected override void OnResume()
    {
        base.OnResume();
        var currentLanguage = AppPreferences.GetLanguage(this);
        if (!string.Equals(appliedLanguage, currentLanguage, StringComparison.Ordinal))
        {
            RecreateWithSessionPreserved();
        }
    }

    protected override void OnStop()
    {
        MouseSessionManager.Instance.OnActivityStopped(IsChangingConfigurations);
        base.OnStop();
    }

    protected void RecreateWithSessionPreserved()
    {
        MouseSessionManager.Instance.SuppressNextStopDisconnect();
        Recreate();
    }
}
