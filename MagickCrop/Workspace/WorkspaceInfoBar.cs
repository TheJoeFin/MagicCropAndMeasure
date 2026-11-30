using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using Wpf.Ui.Controls;

namespace MagickCrop.Workspace;

public sealed class WorkspaceInfoBar : InfoBar
{
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("CloseButton") is ButtonBase close)
            AutomationProperties.SetName(close, "Dismiss notice");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NoticeAutomationPeer(this);

    private sealed class NoticeAutomationPeer(WorkspaceInfoBar bar) : FrameworkElementAutomationPeer(bar)
    {
        protected override string GetNameCore() => bar.Message ?? "";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;
    }
}
