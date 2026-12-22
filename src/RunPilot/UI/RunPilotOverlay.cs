using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot.UI;

internal sealed partial class RunPilotOverlay : CanvasLayer
{
    private static RunPilotOverlay? _instance;
    private PanelContainer _panel = null!;
    private Label _title = null!;
    private Button _masterButton = null!;
    private Button _enterButton = null!;
    private Button _eventButton = null!;
    private Button _syncButton = null!;
    private Button _neuralButton = null!;
    private Button _neuralMapButton = null!;
    private Button _neuralRewardsButton = null!;
    private Button _neuralCardsButton = null!;
    private Button _neuralShopButton = null!;
    private Button _neuralEventsButton = null!;
    private Button _neuralRestButton = null!;
    private Button _neuralTreasureButton = null!;
    private Label _status = null!;
    private Label _route = null!;
    private Label _wiki = null!;
    private double _refreshCountdown;
    private bool _uiReady;
    private bool _dragging;
    private Vector2 _dragOffset;

    internal static bool IsReadyForTesting => _instance?._uiReady == true;

    public static void Start(NGame host)
    {
        if (_instance != null && GodotObject.IsInstanceValid(_instance))
            return;
        _instance = new RunPilotOverlay
        {
            Name = "RunPilotOverlay",
            Layer = 80,
        };
        host.AddChild(_instance);
    }

    public override void _Ready()
    {
        // Mod initializers run before LocManager on some load orders. Build the visible
        // controls from _Process once localization exists instead of failing half-created.
    }

    private void InitializeUi()
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        _panel = new PanelContainer
        {
            Position = new Vector2((float)settings.OverlayX, (float)settings.OverlayY),
            CustomMinimumSize = new Vector2(390, 0),
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.Move,
        };
        _panel.AddThemeStyleboxOverride("panel", SolverUiTokens.CreateBox(
            SolverUiTokens.Palette.Background,
            SolverUiTokens.Palette.Border,
            horizontalPadding: SolverUiTokens.Spacing.Md,
            verticalPadding: SolverUiTokens.Spacing.Sm,
            shadow: true));
        _panel.GuiInput += OnPanelGuiInput;
        AddChild(_panel);

        VBoxContainer layout = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layout.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        _panel.AddChild(layout);

        _title = SolverUiTokens.CreateLabel(
            string.Empty,
            SolverUiTokens.Type.Title,
            SolverUiTokens.Palette.WorldlineGold);
        layout.AddChild(_title);

        HBoxContainer switches = CreateButtonRow();
        layout.AddChild(switches);
        _masterButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        _masterButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _masterButton.Pressed += RunPilotController.ToggleMaster;
        switches.AddChild(_masterButton);
        _enterButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        _enterButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _enterButton.Pressed += RunPilotController.ToggleAutoEnter;
        switches.AddChild(_enterButton);

        HBoxContainer eventRow = CreateButtonRow();
        layout.AddChild(eventRow);
        _eventButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        _eventButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _eventButton.Pressed += RunPilotController.TogglePlayerEvents;
        eventRow.AddChild(_eventButton);
        _syncButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        _syncButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _syncButton.Pressed += RunPilotController.RequestWikiSync;
        eventRow.AddChild(_syncButton);

        _neuralButton = AddNeuralButton(layout, NeuralDomain.Bridge, NeuralDomain.Map, out _neuralMapButton);
        _neuralRewardsButton = AddNeuralButton(layout, NeuralDomain.Rewards, NeuralDomain.CardSelection, out _neuralCardsButton);
        _neuralShopButton = AddNeuralButton(layout, NeuralDomain.Shop, NeuralDomain.Events, out _neuralEventsButton);
        _neuralRestButton = AddNeuralButton(layout, NeuralDomain.Rest, NeuralDomain.Treasure, out _neuralTreasureButton);

        _status = CreateWrappedLabel();
        _route = CreateWrappedLabel();
        _wiki = CreateWrappedLabel();
        layout.AddChild(_status);
        layout.AddChild(_route);
        layout.AddChild(_wiki);

        _uiReady = true;
        SolverLocaleRefresh.Bind(_panel, RefreshText);
        RefreshText();
        RefreshState();
    }

    private static HBoxContainer CreateButtonRow()
    {
        HBoxContainer row = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        return row;
    }

    private Button AddNeuralButton(VBoxContainer parent, NeuralDomain first, NeuralDomain second, out Button secondButton)
    {
        HBoxContainer row = CreateButtonRow();
        parent.AddChild(row);
        Button firstButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        firstButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        firstButton.Pressed += () => RunPilotController.ToggleNeuralDomain(first);
        row.AddChild(firstButton);
        secondButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        secondButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        secondButton.Pressed += () => RunPilotController.ToggleNeuralDomain(second);
        row.AddChild(secondButton);
        return firstButton;
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (inputEvent is not InputEventKey
            {
                Pressed: true,
                Echo: false,
                CtrlPressed: true,
            } key)
            return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return;
        switch (key.Keycode)
        {
            case Key.F7:
                RunPilotController.ToggleMaster();
                GetViewport().SetInputAsHandled();
                break;
            case Key.F8:
                RunPilotController.ToggleAutoEnter();
                GetViewport().SetInputAsHandled();
                break;
            case Key.F5:
                RunPilotController.ToggleNeuralDomain(NeuralDomain.Bridge);
                GetViewport().SetInputAsHandled();
                break;
            case Key.F6:
                RunPilotController.TogglePlayerEvents();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    public override void _Process(double delta)
    {
        if (!_uiReady)
        {
            if (LocManager.Instance == null)
                return;
            InitializeUi();
        }
        _refreshCountdown -= delta;
        if (_refreshCountdown > 0)
            return;
        _refreshCountdown = 0.25;
        RefreshState();
    }

    public override void _ExitTree()
    {
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }

    private void OnPanelGuiInput(InputEvent inputEvent)
    {
        if (!_uiReady)
            return;
        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            if (button.Pressed)
            {
                _dragging = true;
                _dragOffset = _panel.Position - GetViewport().GetMousePosition();
            }
            else if (_dragging)
            {
                _dragging = false;
                RunPilotSettingsStore.Update(RunPilotSettingsStore.Current with
                {
                    OverlayX = _panel.Position.X,
                    OverlayY = _panel.Position.Y,
                });
            }
            GetViewport().SetInputAsHandled();
            return;
        }
        if (inputEvent is not InputEventMouseMotion || !_dragging)
            return;
        Vector2 desired = GetViewport().GetMousePosition() + _dragOffset;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float maxX = Math.Max(0f, viewport.X - _panel.Size.X);
        float maxY = Math.Max(0f, viewport.Y - _panel.Size.Y);
        _panel.Position = new Vector2(
            Mathf.Clamp(desired.X, 0f, maxX),
            Mathf.Clamp(desired.Y, 0f, maxY));
        GetViewport().SetInputAsHandled();
    }

    private static Label CreateWrappedLabel()
    {
        Label label = SolverUiTokens.CreateLabel(
            string.Empty,
            SolverUiTokens.Type.Caption,
            SolverUiTokens.Palette.TextSecondary);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(358, 0);
        return label;
    }

    private void RefreshText()
    {
        if (!_uiReady)
            return;
        _title.Text = SolverText.Get("世界线爬塔");
        _panel.TooltipText = SolverText.Get("拖动窗口空白处移动位置。");
        _masterButton.TooltipText = SolverText.Get("Ctrl+F7：开启或关闭自动战斗与当前房间决策。");
        _enterButton.TooltipText = SolverText.Get("Ctrl+F8：独立控制是否自动选择并进入下一个地图房间。");
        _eventButton.TooltipText = SolverText.Get("Ctrl+F6：开启后由你手动选择事件选项，战斗和其他房间仍自动处理。");
        _neuralButton.TooltipText = SolverText.Get("Ctrl+F5：SpireNet 负责局外决策，CombatSolver 负责全部战斗；关闭后回退启发式 RunPilot。");
        RefreshState();
    }

    private void RefreshState()
    {
        if (!_uiReady)
            return;
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        RunState? run = RunManager.Instance?.DebugOnlyGetState();
        _panel.Visible = run != null;
        _masterButton.Text = SolverText.Get(settings.MasterEnabled ? "总开关：开" : "总开关：关");
        _enterButton.Text = SolverText.Get(settings.AutoEnterRooms ? "自动进房：开" : "自动进房：关");
        _eventButton.Text = SolverText.Get(settings.PlayerChoosesEvents ? "玩家选事件：开" : "玩家选事件：关");
        SolverUiTokens.ApplyButtonStyle(
            _masterButton,
            settings.MasterEnabled ? SolverButtonStyle.Positive : SolverButtonStyle.Secondary);
        SolverUiTokens.ApplyButtonStyle(
            _enterButton,
            settings.AutoEnterRooms ? SolverButtonStyle.Positive : SolverButtonStyle.Secondary);
        SolverUiTokens.ApplyButtonStyle(
            _eventButton,
            settings.PlayerChoosesEvents ? SolverButtonStyle.Highlight : SolverButtonStyle.Secondary);
        _neuralButton.Text = SolverText.Get(settings.NeuralBridgeEnabled ? "神经总控：开" : "神经总控：关");
        SetNeuralButton(_neuralMapButton, NeuralDomain.Map, settings);
        SetNeuralButton(_neuralRewardsButton, NeuralDomain.Rewards, settings);
        SetNeuralButton(_neuralCardsButton, NeuralDomain.CardSelection, settings);
        SetNeuralButton(_neuralShopButton, NeuralDomain.Shop, settings);
        SetNeuralButton(_neuralEventsButton, NeuralDomain.Events, settings);
        SetNeuralButton(_neuralRestButton, NeuralDomain.Rest, settings);
        SetNeuralButton(_neuralTreasureButton, NeuralDomain.Treasure, settings);
        SolverUiTokens.ApplyButtonStyle(
            _neuralButton,
            settings.NeuralBridgeEnabled ? SolverButtonStyle.Highlight : SolverButtonStyle.Secondary);
        _syncButton.Disabled = RunPilotController.IsWikiSyncing;
        _syncButton.Text = SolverText.Get(RunPilotController.IsWikiSyncing ? "正在同步…" : "同步 Wiki");
        _status.Text = SolverText.Format($"状态：{LocalizedStatus()}");
        _route.Text = SolverText.Format($"路线：{RouteSummary()}");
        _wiki.Text = SolverText.Format($"数据：{WikiSummary()}");
    }

    private static void SetNeuralButton(Button button, NeuralDomain domain, RunPilotSettings settings)
    {
        (string Label, bool Enabled) = domain switch
        {
            NeuralDomain.Map => ("神经选路", settings.NeuralMapEnabled),
            NeuralDomain.Rewards => ("神经卡奖", settings.NeuralRewardsEnabled),
            NeuralDomain.CardSelection => ("神经选牌", settings.NeuralCardSelectionEnabled),
            NeuralDomain.Shop => ("神经商店", settings.NeuralShopEnabled),
            NeuralDomain.Events => ("神经事件", settings.NeuralEventsEnabled),
            NeuralDomain.Rest => ("神经篝火", settings.NeuralRestEnabled),
            NeuralDomain.Treasure => ("神经宝箱", settings.NeuralTreasureEnabled),
            _ => ("神经接口", true),
        };
        button.Text = SolverText.Get(Enabled ? $"{Label}：开" : $"{Label}：关");
        SolverUiTokens.ApplyButtonStyle(button, Enabled ? SolverButtonStyle.Positive : SolverButtonStyle.Secondary);
    }

    private string LocalizedStatus()
    {
        string source = RunPilotController.StatusCode switch
        {
            "disabled" => "已关闭",
            "no_run" => "等待跑局",
            "combat" => "战斗搜索与自动出牌中",
            "neural" => "神经网络局外决策中",
            "neural_wait" => "等待神经网络服务，局外操作暂停",
            "map_wait" => "等待你手动选择房间",
            "map" => "规划路线并进入房间",
            "reward" => "评估并领取奖励",
            "shop" => "评估商店商品",
            "event" => "评估事件选项",
            "event_wait" => "等待你手动选择事件",
            "rest" => "选择篝火行动",
            "treasure" => "选择宝箱遗物",
            "card" => "评估卡牌选择",
            "waiting" => "等待游戏动画与状态稳定",
            "manual" => "遇到未知选择，已暂停等待人工处理",
            "error" => "执行异常，已暂停；查看日志",
            _ => "等待游戏状态",
        };
        string text = SolverText.Get(source);
        string detail = RunPilotController.StatusDetail;
        return string.IsNullOrWhiteSpace(detail) ? text : $"{text} · {detail}";
    }

    private static string RouteSummary()
        => string.IsNullOrWhiteSpace(RunPilotController.RouteSummary)
            ? SolverText.Get("尚未规划")
            : RunPilotController.RouteSummary;

    private static string WikiSummary()
        => string.IsNullOrWhiteSpace(RunPilotController.WikiSummary)
            ? SolverText.Get("使用离线启发式")
            : RunPilotController.WikiSummary;
}
