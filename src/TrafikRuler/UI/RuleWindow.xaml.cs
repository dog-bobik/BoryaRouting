using System.IO;
using System.Collections.ObjectModel;
using TrafikRuler.Config;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TrafikRuler.Core;
using TrafikRuler.Localization;

namespace TrafikRuler.UI;

/// <summary>Создание и изменение правила: программа, адаптер, kill-switch.</summary>
internal partial class RuleWindow : Window
{
    internal sealed record AdapterOption(AdapterInfo Info, string Glyph, string Title, string Kind, string Detail, bool IsUsable);

    private readonly Rule _rule;
    private readonly List<AdapterOption> _options = new();
    private bool _syncing;
    private RuleGroup? _group;
    private readonly ObservableCollection<Rule> _members = new();
    internal sealed record GroupEdit(RuleGroup Group, List<Rule> Members);

    public RuleWindow(Rule rule, IReadOnlyList<AdapterInfo> adapters, bool isNew)
    {
        InitializeComponent();
        WindowEffects.Prepare(this, Backdrop.Mica, TitleBar);
        // На небольших экранах окно не должно вылезать за край: содержимое прокручивается.
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        _rule = rule;

        Title = Loc.T(isNew ? "RuleNewTitle" : "RuleEditTitle");
        if (rule.IsDefault)
        {
            Title = rule.DisplayName;
            ProgramFields.Visibility = Visibility.Collapsed;
            DefaultIntro.Visibility = Visibility.Visible;
        }
        Heading.Text = Title;
        SaveButton.Content = Loc.T(isNew ? "Add" : "Save");

        foreach (var a in adapters)
            _options.Add(Describe(a));
        if (!string.IsNullOrEmpty(rule.AdapterId) && adapters.All(a => a.Id != rule.AdapterId))
        {
            // Адаптер из правила сейчас не найден (например, Wi-Fi выключен): оставляем его в списке.
            var missing = new AdapterInfo { Id = rule.AdapterId, Name = rule.AdapterName, Description = Loc.T("AdapterNotFoundNow") };
            _options.Add(new AdapterOption(missing, Glyphs.Globe, rule.AdapterName, "", Loc.T("AdapterNotFoundInSystem"), false));
        }
        AdapterList.ItemsSource = _options;

        int sel = _options.FindIndex(o => o.Info.Id == rule.AdapterId);
        if (sel < 0)
            sel = _options.FindIndex(o => o.IsUsable && o.Info.Kind == AdapterKind.WiFi);
        if (sel < 0)
            sel = _options.FindIndex(o => o.IsUsable);
        AdapterList.SelectedIndex = sel;

        _syncing = true;
        PathBox.Text = rule.ProgramPath;
        ByName.IsChecked = rule.ProgramPath.Length > 0 && rule.MatchesByNameOnly;
        _syncing = false;
        KillSwitch.IsChecked = rule.KillSwitch;
        EnabledToggle.IsChecked = rule.Enabled || (rule.IsDefault && rule.AdapterId.Length == 0);
        UpdateProgramPreview();
        UpdateHint();
    }

    /// <summary>Показывает окно. Возвращает изменённое правило или null, если нажали «Отмена».</summary>
    public static Rule? Edit(Window owner, Rule rule, bool isNew)
    {
        var w = new RuleWindow(rule, AdapterService.GetAll(), isNew) { Owner = owner };
        return w.ShowDialog() == true ? w._rule : null;
    }

    public static GroupEdit? EditGroup(Window owner, RuleGroup group, IReadOnlyList<Rule> members, bool isNew)
    {
        var first = members.FirstOrDefault();
        bool configured = group.AdapterId.Length > 0;
        var seed = new Rule
        {
            AdapterId = configured ? group.AdapterId : first?.AdapterId ?? "",
            AdapterName = configured ? group.AdapterName : first?.AdapterName ?? "",
            KillSwitch = configured ? group.KillSwitch : first?.KillSwitch == true,
            Enabled = group.Enabled,
        };
        var w = new RuleWindow(seed, AdapterService.GetAll(), isNew) { Owner = owner, _group = group };
        w.Title = Loc.T(isNew ? "AddGroupedRule" : "EditGroup");
        w.Heading.Text = w.Title;
        w.ProgramFields.Visibility = Visibility.Collapsed;
        w.GroupFields.Visibility = Visibility.Visible;
        w.GroupName.Text = group.Name;
        foreach (var member in members)
            w._members.Add(member.Clone());
        w.GroupProcesses.ItemsSource = w._members;
        return w.ShowDialog() == true ? new GroupEdit(w._group!, w._members.ToList()) : null;
    }

    private void OnGroupPickRunning(object sender, RoutedEventArgs e)
    {
        foreach (var path in ProcessPickerWindow.PickMany(this))
            AddMember(path);
    }

    private void OnGroupBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Loc.T("FileFilterExe"), Title = Loc.T("FileDialogTitle"), Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            foreach (var path in dialog.FileNames)
                AddMember(path);
    }

    private void OnGroupPathKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        string path = GroupPath.Text.Trim().Trim('"');
        if (path.Length == 0) return;
        if (path.IndexOfAny(['\\', '/']) >= 0 && !File.Exists(path)
            && !ConfirmWindow.Ask(this, Loc.T("FileNotFoundTitle"), Loc.T("FileNotFoundText", path), Loc.T("Add")))
            return;
        AddMember(path);
        GroupPath.Clear();
    }

    private void AddMember(string path)
    {
        if (_members.All(r => !r.ProgramPath.Equals(path, StringComparison.OrdinalIgnoreCase)))
            _members.Add(new Rule { ProgramPath = path });
    }

    private void OnGroupRemove(object sender, RoutedEventArgs e)
    {
        foreach (var member in GroupProcesses.SelectedItems.Cast<Rule>().ToArray())
            _members.Remove(member);
    }

    private static AdapterOption Describe(AdapterInfo a)
    {
        string ip = a.IPv4 is { } v4 ? Addr.Format(v4) : Loc.T("NoIPv4");
        string detail = a.IsUp ? $"{ip} · {a.Description}" : Loc.T("AdapterDisconnectedDetail", a.Description);
        return new AdapterOption(a, Glyphs.ForAdapter(a.Kind), a.Name, a.KindLabel, detail, a.IsUsable);
    }

    private void OnPathChanged(object sender, TextChangedEventArgs e) => UpdateProgramPreview();

    private void OnByNameChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;
        if (ByName.IsChecked == true)
            PathBox.Text = Path.GetFileName(PathBox.Text.Trim().Trim('"'));
        UpdateProgramPreview();
    }

    private void UpdateProgramPreview()
    {
        string path = PathBox.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            ProgramName.Text = Loc.T("ProgramNotSelected");
            ProgramDetail.Text = Loc.T("ProgramPickHint");
            ProgramIcon.Source = null;
            ProgramGlyph.Visibility = Visibility.Visible;
            return;
        }
        bool byName = path.IndexOfAny(['\\', '/']) < 0;
        ProgramName.Text = Path.GetFileName(path);
        ProgramDetail.Text = byName ? Loc.T("ProgramAnyExe") : path;
        var icon = byName ? null : IconCache.Get(path);
        ProgramIcon.Source = icon;
        ProgramGlyph.Visibility = icon == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAdapterChanged(object sender, SelectionChangedEventArgs e) => UpdateHint();

    private void UpdateHint()
    {
        var a = (AdapterList.SelectedItem as AdapterOption)?.Info;
        string hint = a switch
        {
            null => Loc.T("HintSelectAdapter"),
            { IsUp: false } => Loc.T("HintAdapterDown"),
            { IPv4: null } => Loc.T("HintNoIPv4"),
            { HasGateway: false, Kind: not AdapterKind.Vpn } => Loc.T("HintNoGateway"),
            { IPv6: null } => Loc.T("HintNoIPv6"),
            _ => "",
        };
        HintText.Text = hint;
        HintBar.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPickRunning(object sender, RoutedEventArgs e)
    {
        var path = ProcessPickerWindow.Pick(this);
        if (path == null)
            return;
        _syncing = true;
        ByName.IsChecked = false;
        _syncing = false;
        PathBox.Text = path;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = Loc.T("FileFilterExe"),
            Title = Loc.T("FileDialogTitle"),
        };
        string current = PathBox.Text.Trim().Trim('"');
        if (File.Exists(current))
        {
            dlg.InitialDirectory = Path.GetDirectoryName(current);
            dlg.FileName = Path.GetFileName(current);
        }
        if (dlg.ShowDialog(this) != true)
            return;
        _syncing = true;
        ByName.IsChecked = false;
        _syncing = false;
        PathBox.Text = dlg.FileName;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_group != null)
        {
            SaveGroup();
            return;
        }
        string path = PathBox.Text.Trim().Trim('"');
        if (!_rule.IsDefault && path.Length == 0)
        {
            ConfirmWindow.Info(this, Loc.T("ProgramNotSelected"), Loc.T("NoProgramText"));
            return;
        }
        bool byName = ByName.IsChecked == true || path.IndexOfAny(['\\', '/']) < 0;
        if (!_rule.IsDefault && !byName && !File.Exists(path)
            && !ConfirmWindow.Ask(this, Loc.T("FileNotFoundTitle"), Loc.T("FileNotFoundText", path), Loc.T("Save")))
            return;
        if (AdapterList.SelectedItem is not AdapterOption option)
        {
            ConfirmWindow.Info(this, Loc.T("NoAdapterTitle"), Loc.T("NoAdapterText"));
            return;
        }

        if (!_rule.IsDefault)
            _rule.ProgramPath = byName ? Path.GetFileName(path) : path;
        _rule.AdapterId = option.Info.Id;
        _rule.AdapterName = option.Info.Name;
        _rule.KillSwitch = KillSwitch.IsChecked == true;
        _rule.Enabled = EnabledToggle.IsChecked == true;
        DialogResult = true;
    }

    private void SaveGroup()
    {
        string name = GroupName.Text.Trim();
        if (name.Length == 0 || _members.Count == 0)
        {
            ConfirmWindow.Info(this, Loc.T("GroupRuleLabel"), Loc.T("GroupRequiredFields"));
            return;
        }
        if (AdapterList.SelectedItem is not AdapterOption option)
        {
            ConfirmWindow.Info(this, Loc.T("NoAdapterTitle"), Loc.T("NoAdapterText"));
            return;
        }
        var group = new RuleGroup
        {
            Id = _group!.Id, Name = name, Enabled = EnabledToggle.IsChecked == true,
            AdapterId = option.Info.Id, AdapterName = option.Info.Name, KillSwitch = KillSwitch.IsChecked == true,
        };
        foreach (var member in _members)
        {
            member.GroupId = group.Id;
            member.AdapterId = group.AdapterId;
            member.AdapterName = group.AdapterName;
            member.KillSwitch = group.KillSwitch;
        }
        _group = group;
        DialogResult = true;
    }
}
