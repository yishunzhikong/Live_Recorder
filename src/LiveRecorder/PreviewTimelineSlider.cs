using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LiveRecorder;

/// <summary>区分用户调整的进度位置和控件自身产生的数值变化。</summary>
public sealed class PreviewTimelineSlider : Slider
{
    /// <summary>控件是否正在处理用户输入或无障碍定位。</summary>
    internal bool IsChangingFromInput { get; private set; }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerRoutedEventArgs e) => ChangeFromInput(() => base.OnPointerPressed(e));

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) => ChangeFromInput(() => base.OnPointerWheelChanged(e));

    /// <inheritdoc />
    protected override void OnKeyDown(KeyRoutedEventArgs e) => ChangeFromInput(() => base.OnKeyDown(e));

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new TimelinePeer(this);

    private void ChangeFromInput(Action change)
    {
        bool wasChanging = IsChangingFromInput;
        IsChangingFromInput = true;
        try { change(); }
        finally { IsChangingFromInput = wasChanging; }
    }

    private sealed class TimelinePeer(PreviewTimelineSlider owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override string GetClassNameCore() => nameof(Slider);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);

        bool IRangeValueProvider.IsReadOnly => !owner.IsEnabled;
        double IRangeValueProvider.LargeChange => owner.LargeChange;
        double IRangeValueProvider.SmallChange => owner.SmallChange;
        double IRangeValueProvider.Maximum => owner.Maximum;
        double IRangeValueProvider.Minimum => owner.Minimum;
        double IRangeValueProvider.Value => owner.Value;

        void IRangeValueProvider.SetValue(double value)
        {
            if (!owner.IsEnabled)
                throw new InvalidOperationException();
            if (!double.IsFinite(value) || value < owner.Minimum || value > owner.Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            owner.ChangeFromInput(() => owner.Value = value);
        }
    }
}
