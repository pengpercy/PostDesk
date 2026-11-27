using Avalonia.Animation.Easings;
using Avalonia.Controls;

namespace PostDesk.Controls;

internal sealed class SlideAnimation(Control owner, double durationMilliseconds)
{
    private Action<double>? _apply;
    private TimeSpan? _startTime;
    private bool _framePending;

    internal TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(durationMilliseconds);
    internal Easing Easing { get; set; } = new CubicEaseOut();

    internal void Start(Action<double> apply)
    {
        _apply = apply;
        _startTime = null;
        RequestFrame();
    }

    internal void Stop() => _apply = null;

    private void RequestFrame()
    {
        if (_framePending || TopLevel.GetTopLevel(owner) is not { } topLevel) return;
        _framePending = true;
        topLevel.RequestAnimationFrame(Update);
    }

    private void Update(TimeSpan timestamp)
    {
        _framePending = false;
        if (_apply is not { } apply) return;

        _startTime ??= timestamp;
        var elapsed = timestamp - _startTime.Value;
        if (elapsed >= Duration)
        {
            _apply = null;
            apply(1);
            return;
        }

        apply(Easing.Ease(elapsed / Duration));
        RequestFrame();
    }
}
