using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using PhasmoTimer;
using Localization = PhasmoTimer.Localization;

/// <summary>Keeps canonical text for reversible language changes, including live dynamic rows.</summary>
public sealed class UiLocalizer
{
    sealed class TextState { public string Canonical = "", Displayed = ""; }
    readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, TextState>> states = new();
    // Live event callbacks must translate before assigning, so no intermediate language is visible.
    public void SetText(DependencyObject node, DependencyProperty property, string canonical, string language)
    {
        var properties = states.GetOrCreateValue(node);
        if(!properties.TryGetValue(property, out var state)) properties[property] = state = new TextState();
        state.Canonical = canonical;
        state.Displayed = Localization.Translate(canonical, language);
        if(!Equals(node.GetValue(property), state.Displayed)) node.SetValue(property, state.Displayed);
    }
    void Text(DependencyObject node, DependencyProperty property, string language)
    {
        if(node.GetValue(property) is not string value) return;
        var properties = states.GetOrCreateValue(node);
        if(!properties.TryGetValue(property, out var state)) properties[property] = state = new TextState {Canonical = value, Displayed = value};
        else if(value != state.Displayed) state.Canonical = value;
        string translated = Localization.Translate(state.Canonical, language);
        if(translated != value) node.SetValue(property, translated);
        state.Displayed = translated;
    }
    public void Apply(DependencyObject root, string language)
    {
        if(root is Window) Text(root, Window.TitleProperty, language);
        if(root is FrameworkElement) Text(root, FrameworkElement.ToolTipProperty, language);
        // Language choices are native names; numeric multiplier choices are language independent.
        if(root is ComboBox) return;
        if(root is TextBlock) Text(root, TextBlock.TextProperty, language);
        if(root is ContentControl) Text(root, ContentControl.ContentProperty, language);
        foreach(object child in LogicalTreeHelper.GetChildren(root))
            if(child is DependencyObject node) Apply(node, language);
    }
}
