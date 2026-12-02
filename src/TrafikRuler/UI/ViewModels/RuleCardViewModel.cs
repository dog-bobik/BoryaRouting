using System.Windows.Media;
using TrafikRuler.Config;
using TrafikRuler.Core;
using TrafikRuler.Localization;

namespace TrafikRuler.UI.ViewModels;

/// <summary>Карточка правила: состояние, адаптер, счётчики и график скорости.</summary>
internal sealed class RuleCardViewModel : ObservableObject
{
    private readonly Action<RuleCardViewModel> _onToggled;
    private readonly SpeedHistory _down = new();
    private readonly SpeedHistory _up = new();
    private long _lastIn = -1, _lastOut = -1;

    private RuleView _view;
    private string _stateText = "", _stateKind = "Off", _adapterText = "", _adapterGlyph = Glyphs.Globe;
    private string _statsText = "", _downSpeed = Format.Speed(0), _upSpeed = Format.Speed(0);
    private int _processes;
    private double[] _downHistory = new double[SpeedHistory.Length];
    private double[] _upHistory = new double[SpeedHistory.Length];

    public RuleCardViewModel(RuleView view, Action<RuleCardViewModel> onToggled)
    {
        _view = view;
        _onToggled = onToggled;
        Icon = IconCache.Get(view.Rule.ProgramPath);
        Update(view, paused: false);
    }

    public RuleGroup? Group { get; private set; }
    public bool IsGroup => Group != null;
    public bool IsGroupMember => Rule.GroupId.HasValue;
    private bool _expanded;
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) OnPropertyChanged(nameof(ExpandGlyph)); } }
    public string ExpandGlyph => Expanded ? Glyphs.Up : Glyphs.Down;
    public string FallbackGlyph => IsGroup ? Glyphs.Folder : Glyphs.App;
    internal RuleStats Stats => _view.Stats;

    public void UpdateGroup(RuleGroup group, bool paused)
    {
        Group = group;
        Update(_view, paused);
        AdapterGlyph = Glyphs.Folder;
        AdapterText = group.AdapterName.Length > 0 ? group.AdapterName : Loc.T("GroupRuleLabel");
        if (group.Enabled)
            (StateText, StateKind) = paused ? (Loc.T("StatePaused"), "Off") : (Loc.T("GroupEnabledState"), "Ok");
    }

    public Guid Id => _view.Rule.Id;
    public Rule Rule => _view.Rule;
    public ImageSource? Icon { get; private set; }
    public bool HasIcon => Icon != null;
    public string Name => Group?.Name ?? _view.Rule.DisplayName;
    public bool CanToggle => !Rule.IsDefault || Rule.AdapterId.Length > 0;
    public string PathText => Group?.Name ?? (Rule.IsDefault ? Loc.T("DefaultRuleIntro") : _view.Rule.MatchesByNameOnly ? Loc.T("AnyFolder", _view.Rule.ProgramPath) : _view.Rule.ProgramPath);

    public bool IsEnabled
    {
        get => Group?.Enabled ?? _view.Rule.Enabled;
        set
        {
            if (!CanToggle || IsEnabled == value)
                return;
            if (Group is { } group) group.Enabled = value;
            else _view.Rule.Enabled = value;
            OnPropertyChanged();
            _onToggled(this);
        }
    }

    public string StateText { get => _stateText; private set => Set(ref _stateText, value); }

    /// <summary>Ok, Warn, Error или Off: от этого зависит цвет плашки состояния.</summary>
    public string StateKind { get => _stateKind; private set => Set(ref _stateKind, value); }

    public string AdapterText { get => _adapterText; private set => Set(ref _adapterText, value); }
    public string AdapterGlyph { get => _adapterGlyph; private set => Set(ref _adapterGlyph, value); }
    public string StatsText { get => _statsText; private set => Set(ref _statsText, value); }
    public string DownSpeed { get => _downSpeed; private set => Set(ref _downSpeed, value); }
    public string UpSpeed { get => _upSpeed; private set => Set(ref _upSpeed, value); }
    public double[] DownHistory { get => _downHistory; private set => Set(ref _downHistory, value); }
    public double[] UpHistory { get => _upHistory; private set => Set(ref _upHistory, value); }

    public int Processes
    {
        get => _processes;
        set
        {
            if (Set(ref _processes, value))
                UpdateStats();
        }
    }

    public void Update(RuleView view, bool paused)
    {
        bool pathChanged = !string.Equals(view.Rule.ProgramPath, _view.Rule.ProgramPath, StringComparison.OrdinalIgnoreCase);
        _view = view;
        if (pathChanged)
        {
            Icon = IconCache.Get(view.Rule.ProgramPath);
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(HasIcon));
        }
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsGroupMember));
        OnPropertyChanged(nameof(PathText));
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(CanToggle));

        var target = view.Target;
        if (target != null)
        {
            string ip = target.IPv4 is { } a ? Addr.Format(a) : Loc.T("NoIPv4");
            AdapterText = $"{target.Name} · {ip}";
            AdapterGlyph = Glyphs.ForAdapter(target.Kind);
        }
        else if (!CanToggle)
        {
            AdapterText = Loc.T("DefaultAdapterNotSet");
            AdapterGlyph = Glyphs.Globe;
        }
        else
        {
            AdapterText = Loc.T("AdapterMissingCard", string.IsNullOrEmpty(view.Rule.AdapterName) ? Loc.T("AdapterWord") : view.Rule.AdapterName);
            AdapterGlyph = Glyphs.Globe;
        }

        (StateText, StateKind) = view.State switch
        {
            RuleState.Active => (Loc.T("StateActive"), "Ok"),
            RuleState.Blocking => (Loc.T("StateBlocking"), "Error"),
            RuleState.Waiting => (Loc.T("StateWaiting"), "Warn"),
            _ => (paused && view.Rule.Enabled ? Loc.T("StatePaused") : Loc.T("StateOff"), "Off"),
        };
        UpdateStats();
    }

    /// <summary>Раз в секунду: скорость и график.</summary>
    public void Sample()
    {
        long inBytes = Interlocked.Read(ref _view.Stats.BytesIn);
        long outBytes = Interlocked.Read(ref _view.Stats.BytesOut);
        double down = _lastIn < 0 ? 0 : Math.Max(0, inBytes - _lastIn);
        double up = _lastOut < 0 ? 0 : Math.Max(0, outBytes - _lastOut);
        _lastIn = inBytes;
        _lastOut = outBytes;
        _down.Push(down);
        _up.Push(up);
        DownHistory = _down.ToArray();
        UpHistory = _up.ToArray();
        DownSpeed = Format.Speed(down);
        UpSpeed = Format.Speed(up);
        CurrentDown = down;
        CurrentUp = up;
        UpdateStats();
    }

    public double CurrentDown { get; private set; }
    public double CurrentUp { get; private set; }

    private void UpdateStats()
    {
        var s = _view.Stats;
        var parts = new List<string>
        {
            Loc.Plural("PluralProcesses", _processes),
            Loc.Plural("PluralConnections", Volatile.Read(ref s.ActiveFlows)),
            "↑ " + Format.Bytes(Interlocked.Read(ref s.BytesOut)),
            "↓ " + Format.Bytes(Interlocked.Read(ref s.BytesIn)),
        };
        long reset = Interlocked.Read(ref s.ConnectionsReset);
        if (reset > 0)
            parts.Add(Loc.T("StatsReset", reset));
        long blocked = Interlocked.Read(ref s.PacketsBlocked);
        if (blocked > 0)
            parts.Add(Loc.T("StatsBlocked", blocked));
        StatsText = string.Join("  ·  ", parts);
    }
}
