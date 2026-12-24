using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Toastie;

/// <summary>
/// An on/off switch. Narrator and other assistive tools flip a CheckBox without raising Click, which is what the
/// windows listen for, so the switch would move and nothing would change. This raises Click for them too.
/// </summary>
public sealed class SwitchBox : CheckBox
{
    private bool _clicking;

    protected override void OnClick()
    {
        _clicking = true;
        try { base.OnClick(); }
        finally { _clicking = false; }
    }

    protected override void OnToggle()
    {
        base.OnToggle();
        if (!_clicking) RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }
}

/// <summary>The same for the toggle buttons on the capture and recording bars.</summary>
public sealed class OptionButton : ToggleButton
{
    private bool _clicking;

    protected override void OnClick()
    {
        _clicking = true;
        try { base.OnClick(); }
        finally { _clicking = false; }
    }

    protected override void OnToggle()
    {
        base.OnToggle();
        if (!_clicking) RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }
}