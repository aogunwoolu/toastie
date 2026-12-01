using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace Toastie;

/// <summary>Tells screen readers about results that appear without a window changing ("Copied to the clipboard.").</summary>
public static class Announcer
{
    public static void Say(string message)
    {
        var window = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.IsActive)
                     ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
        if (window is null) return;
        var peer = UIElementAutomationPeer.FromElement(window) ?? UIElementAutomationPeer.CreatePeerForElement(window);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, message, "Toastie");
    }
}
