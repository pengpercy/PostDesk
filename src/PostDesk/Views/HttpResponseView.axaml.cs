using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PostDesk.Views;

public partial class HttpResponseView : UserControl
{
    private readonly DispatcherTimer _closeTimer;
    private Popup? _activePopup;
    private Control? _activeTrigger;
    private Control? _activeCard;
    private TopLevel? _hookedTopLevel;
    private bool _isPointerDownInCard;

    public HttpResponseView()
    {
        InitializeComponent();
        // 240ms 移出防抖，并在 Tick 时严格校验：
        // 1) 不启用 Popup.IsLightDismissEnabled，避免 LightDismissOverlayLayer 拦截父窗口悬停事件（导致无法在 3 个指标徽章间顺滑切换）；
        // 2) 只要鼠标在触发区/卡片内、正在卡片内拖拽选字（即使拖出边界），或卡片内已获得焦点准备复制，绝不自动关闭；
        // 3) 点击弹窗外部、按 Esc、切换窗口焦点或悬停到其他触发区时立即关闭。
        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (ShouldKeepActivePopupOpen()) return;
            CloseAllMetricPopups();
        };

        HookCardSelectionEvents(TimePopupCard);
        HookCardSelectionEvents(SizePopupCard);
        HookCardSelectionEvents(NetworkPopupCard);

        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void LayoutTabUnderline(object? sender, EventArgs e) => SelectedTabUnderline.MoveUnder(ResponseTabButtons);

    private void HookCardSelectionEvents(Control card)
    {
        card.AddHandler(PointerPressedEvent, OnCardPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        card.AddHandler(PointerReleasedEvent, OnCardPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        card.AddHandler(PointerCaptureLostEvent, OnCardPointerCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
        card.AddHandler(KeyDownEvent, OnCardKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        UnhookTopLevel();
        _hookedTopLevel = TopLevel.GetTopLevel(this);
        if (_hookedTopLevel is null) return;

        _hookedTopLevel.AddHandler(PointerPressedEvent, OnTopLevelPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _hookedTopLevel.AddHandler(KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (_hookedTopLevel is Window win)
            win.Deactivated += OnWindowDeactivated;
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _closeTimer.Stop();
        CloseAllMetricPopups();
        UnhookTopLevel();
    }

    private void UnhookTopLevel()
    {
        if (_hookedTopLevel is null) return;
        _hookedTopLevel.RemoveHandler(PointerPressedEvent, OnTopLevelPointerPressed);
        _hookedTopLevel.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
        if (_hookedTopLevel is Window win)
            win.Deactivated -= OnWindowDeactivated;
        _hookedTopLevel = null;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_activePopup?.IsOpen == true)
            CloseAllMetricPopups();
    }

    private void OnTopLevelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_activePopup is null || !_activePopup.IsOpen) return;
        // 点击落在当前触发区或卡片内部时不关闭；点击主窗口其他任意区域立即关闭
        if (e.Source is Visual v)
        {
            if (_activeCard is not null && (ReferenceEquals(v, _activeCard) || _activeCard.IsVisualAncestorOf(v)))
                return;
            if (_activeTrigger is not null && (ReferenceEquals(v, _activeTrigger) || _activeTrigger.IsVisualAncestorOf(v)))
                return;
        }
        CloseAllMetricPopups();
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _activePopup?.IsOpen == true)
            CloseAllMetricPopups();
    }

    private void OnCardKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _activePopup?.IsOpen == true)
            CloseAllMetricPopups();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _isPointerDownInCard = true;
        _closeTimer.Stop();
    }

    private void OnCardPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isPointerDownInCard = false;
        _closeTimer.Stop();
    }

    private void OnCardPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _isPointerDownInCard = false;
    }

    private bool ShouldKeepActivePopupOpen()
    {
        if (_activePopup is null || !_activePopup.IsOpen) return false;
        if (_isPointerDownInCard) return true;
        if (_activeTrigger?.IsPointerOver == true) return true;
        if (_activeCard?.IsPointerOver == true) return true;
        if (_activeCard?.IsKeyboardFocusWithin == true) return true;
        return false;
    }

    private void OnTimeTriggerEntered(object? sender, PointerEventArgs e) => OpenMetricPopup(TimePopup, TimeTrigger, TimePopupCard);
    private void OnSizeTriggerEntered(object? sender, PointerEventArgs e) => OpenMetricPopup(SizePopup, SizeTrigger, SizePopupCard);
    private void OnNetworkTriggerEntered(object? sender, PointerEventArgs e) => OpenMetricPopup(NetworkPopup, NetworkTrigger, NetworkPopupCard);

    private void OnPopupEntered(object? sender, PointerEventArgs e) => _closeTimer.Stop();

    private void OnMetricAreaExited(object? sender, PointerEventArgs e)
    {
        if (ShouldKeepActivePopupOpen()) return;
        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void OpenMetricPopup(Popup target, Control trigger, Control card)
    {
        _closeTimer.Stop();
        if (!ReferenceEquals(_activePopup, target))
            CloseAllMetricPopups();
        _activePopup = target;
        _activeTrigger = trigger;
        _activeCard = card;
        target.IsOpen = true;
    }

    private void CloseAllMetricPopups()
    {
        _closeTimer.Stop();
        _isPointerDownInCard = false;
        if (TimePopup.IsOpen) TimePopup.IsOpen = false;
        if (SizePopup.IsOpen) SizePopup.IsOpen = false;
        if (NetworkPopup.IsOpen) NetworkPopup.IsOpen = false;
        _activePopup = null;
        _activeTrigger = null;
        _activeCard = null;
    }
}
