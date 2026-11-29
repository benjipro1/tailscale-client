using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TailscaleClient.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace TailscaleClient.Views;

public sealed partial class Home : Page, INotifyPropertyChanged
{
    // Below this width the list and the details take turns instead of sitting side by side.
    private const double TwoPaneMinWidth = 760;

    private Core.Types.Status _status = null;
    private Core.Types.Profile _profile = null;

    public event PropertyChangedEventHandler PropertyChanged;
    public void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private string _username = "Guest";
    public string UserName
    {
        get => _username;
        set
        {
            _username = value;
            OnPropertyChanged();
        }
    }

    private string _profilePicture = "ms-appx:///Assets/Misc/Guest.png";
    public string ProfilePicture
    {
        get => _profilePicture;
        set
        {
            _profilePicture = value;
            OnPropertyChanged();
        }
    }

    private string _amIConnected = "Connected as";
    public string AmIConnected
    {
        get => _amIConnected;
        set
        {
            _amIConnected = value;
            OnPropertyChanged();
        }
    }

    private string UserID = "";

    // Every device in the tailnet by ID, and the ones the filters let through, in list order.
    private readonly Dictionary<string, DeviceItem> _items = [];
    private readonly ObservableCollection<DeviceItem> _visible = [];
    private string _selfId;
    private string _selectedId;
    private bool _syncing;

    private bool _narrow;
    private bool _narrowShowsDetails;

    public Home()
    {
        InitializeComponent();
        DeviceList.ItemsSource = _visible;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        Messaging.Instance.MessageReceived += OnMessage;
        UpdateUI();
    }

    // Pages are recreated on every navigation, so stop listening once this one is gone.
    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        Messaging.Instance.MessageReceived -= OnMessage;
    }

    private void OnMessage(object sender, Messaging.CoreMessagingEvent e)
    {
        if (e.Kind == Messaging.MessageKind.IPNBusUpdate && (e.Key == "NetMap" || e.Key == "State"))
        {
            DispatcherQueue.TryEnqueue(UpdateUI);
        }
        else if (e.Kind == Messaging.MessageKind.ProfileSwitch)
        {
            // A different tailnet makes the previous search and selection meaningless.
            DispatcherQueue.TryEnqueue(() =>
            {
                SearchBox.Text = "";
                _selectedId = null;
                _narrowShowsDetails = false;
                UpdateUI();
            });
        }
    }

    private void UpdateUI()
    {
        _status = API.GetStatus();
        _profile = API.GetCurrentUser();

        UserID = _status.Self.UserID.ToString();

        // A tagged device belongs to its tags, not to a user, so "mine" would match nothing.
        var isTagged = _status.Self.Tags?.Count > 0;
        OwnedOnly.IsEnabled = !isTagged;
        if (isTagged)
        {
            OwnedOnly.IsChecked = false;
        }
        ToolTipService.SetToolTip(OwnedOnlyWrapper, isTagged
            ? "This device is tagged, so it has no owner."
            : "Show only devices owned by you");
        UserName = _profile.UserProfile.DisplayName;
        var pfp = _profile.UserProfile.ProfilePicURL;

        // the spacing really bothered me.
        UserNameBlock.Margin = new(string.IsNullOrEmpty(UserName) ? -4 : 4, 5, 12, 0);

        if (Uri.TryCreate(pfp, UriKind.Absolute, out _))
        {
            ProfilePicture = pfp;
        }

        if (_status.BackendState != "Running")
        {
            AmIConnected = _status.BackendState switch
            {
                "Starting" => "Attempting to connect as",
                "NeedsLogin" => "Login required",
                _ => "Disconnected, logged in as"
            };

            _items.Clear();
            ApplyFilters();
            return;
        }

        AmIConnected = "Connected as";

        // Update the existing items in place; add new devices and drop the ones that left.
        var seen = new HashSet<string>();
        void Upsert(Core.Types.PeerInfo peer, bool isSelf)
        {
            var id = string.IsNullOrEmpty(peer.ID) ? peer.PublicKey : peer.ID;
            if (!_items.TryGetValue(id, out var item))
            {
                item = new DeviceItem(id);
                _items[id] = item;
            }
            item.Update(peer, _status.User, isSelf);
            seen.Add(id);
            if (isSelf)
            {
                _selfId = id;
            }
        }

        Upsert(_status.Self, isSelf: true);
        foreach ((_, var peer) in _status.Peer ?? [])
        {
            Upsert(peer, isSelf: false);
        }
        foreach (var stale in _items.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            _items.Remove(stale);
        }

        _selectedId ??= _selfId;
        ApplyFilters();
    }

    #region List

    private void ApplyFilters()
    {
        var query = SearchBox.Text.Trim();
        var ownedOnly = OwnedOnly.IsChecked == true;

        // This device always comes first; the rest go alphabetically.
        var others = _items.Values
            .Where(d => !d.IsSelf)
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var matching = others
            .Where(d => (!ownedOnly || d.OwnerId == UserID) && d.Matches(query))
            .ToList();

        var desired = new List<DeviceItem>();
        if (_selfId != null && _items.TryGetValue(_selfId, out var self) && self.Matches(query))
        {
            desired.Add(self);
        }
        desired.AddRange(matching);

        SyncVisible(desired);

        CountText.Text = _items.Count == 0
            ? ""
            : matching.Count == others.Count
                ? $"{others.Count} other device{(others.Count == 1 ? "" : "s")}"
                : $"{matching.Count} of {others.Count} other devices";

        if (_items.Count == 0)
        {
            NoResults.Text = "Not connected to a tailnet.";
            NoResults.Visibility = Visibility.Visible;
        }
        else if (desired.Count == 0)
        {
            NoResults.Text = "No devices match your search.";
            NoResults.Visibility = Visibility.Visible;
        }
        else
        {
            NoResults.Visibility = Visibility.Collapsed;
        }

        ShowSelected();
    }

    // Brings the visible list to `desired` with the fewest changes, so the ListView keeps
    // its scroll position and the containers of unchanged rows.
    private void SyncVisible(List<DeviceItem> desired)
    {
        _syncing = true;
        try
        {
            var keep = desired.ToHashSet();
            for (var i = _visible.Count - 1; i >= 0; i--)
            {
                if (!keep.Contains(_visible[i]))
                {
                    _visible.RemoveAt(i);
                }
            }

            for (var i = 0; i < desired.Count; i++)
            {
                if (i < _visible.Count && _visible[i] == desired[i])
                {
                    continue;
                }
                var current = _visible.IndexOf(desired[i]);
                if (current >= 0)
                {
                    _visible.RemoveAt(current);
                }
                _visible.Insert(i, desired[i]);
            }

            // Removing a row clears its selection, so put it back.
            var selected = _selectedId != null && _items.TryGetValue(_selectedId, out var item) && _visible.Contains(item) ? item : null;
            if (DeviceList.SelectedItem != selected)
            {
                DeviceList.SelectedItem = selected;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ShowSelected()
    {
        if (_items.Count == 0)
        {
            Details.ShowEmpty(_status?.BackendState == "NeedsLogin"
                ? "Log in to see the devices in your tailnet."
                : "Connect to Tailscale to see the devices in your tailnet.");
            _narrowShowsDetails = false;
        }
        else if (_selectedId != null && _items.TryGetValue(_selectedId, out var item))
        {
            // Stays on the device even while a search hides it from the list.
            Details.Show(item);
        }
        else
        {
            Details.ShowEmpty("This device is no longer in the tailnet.");
        }
        UpdateLayoutMode();
    }

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || DeviceList.SelectedItem is not DeviceItem item)
        {
            return;
        }
        _selectedId = item.Id;
        Details.Show(item);
    }

    private void DeviceList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DeviceItem item)
        {
            _selectedId = item.Id;
            Details.Show(item);
            if (_narrow)
            {
                _narrowShowsDetails = true;
                UpdateLayoutMode();
            }
        }
    }

    private void DeviceList_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var source = e.OriginalSource as FrameworkElement;
        var item = source?.DataContext as DeviceItem ?? (source as ListViewItem)?.Content as DeviceItem;
        if (item == null)
        {
            return;
        }

        var menu = new MenuFlyout();
        if (!item.IsSelf)
        {
            var ping = new MenuFlyoutItem { Text = "Ping", Icon = new FontIcon { Glyph = "" }, IsEnabled = item.IPv4 != null || item.IPv6 != null };
            ping.Click += (s, a) =>
            {
                DeviceList.SelectedItem = item;
                _selectedId = item.Id;
                Details.Show(item);
                if (_narrow)
                {
                    _narrowShowsDetails = true;
                    UpdateLayoutMode();
                }
                Details.StartPing();
            };
            menu.Items.Add(ping);
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(CopyItem("Copy IPv4 address", item.IPv4, ""));
        menu.Items.Add(CopyItem("Copy IPv6 address", item.IPv6, null));
        menu.Items.Add(CopyItem("Copy MagicDNS name", item.DNSName, null));

        if (e.TryGetPosition(source, out var point))
        {
            menu.ShowAt(source, point);
        }
        else
        {
            menu.ShowAt(source);
        }
        e.Handled = true;
    }

    private static MenuFlyoutItem CopyItem(string text, string value, string glyph)
    {
        var menuItem = new MenuFlyoutItem { Text = text, IsEnabled = value != null };
        if (glyph != null)
        {
            menuItem.Icon = new FontIcon { Glyph = glyph };
        }
        menuItem.Click += (s, e) =>
        {
            var data = new DataPackage();
            data.SetText(value);
            Clipboard.SetContent(data);
        };
        return menuItem;
    }

    private void FiltersChanged(object s, RoutedEventArgs e) => ApplyFilters();
    private void SearchTextChanged(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e) => ApplyFilters();

    private void SearchKeyDown(object s, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && SearchBox.Text != "")
        {
            SearchBox.Text = "";
            e.Handled = true;
        }
    }

    #endregion

    #region Layout

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < TwoPaneMinWidth;
        if (narrow != _narrow)
        {
            _narrow = narrow;
            UpdateLayoutMode();
        }
    }

    private void UpdateLayoutMode()
    {
        if (!_narrow)
        {
            ListPane.Visibility = Visibility.Visible;
            DetailsPane.Visibility = Visibility.Visible;
            Grid.SetColumn(DetailsPane, 1);
            ListColumn.Width = new GridLength(340);
            DetailsColumn.Width = new GridLength(1, GridUnitType.Star);
            PanesGrid.ColumnSpacing = 12;
            BackButton.Visibility = Visibility.Collapsed;
            return;
        }

        // One pane at a time, filling the width.
        ListColumn.Width = new GridLength(1, GridUnitType.Star);
        DetailsColumn.Width = new GridLength(0);
        PanesGrid.ColumnSpacing = 0;
        Grid.SetColumn(DetailsPane, 0);
        ListPane.Visibility = _narrowShowsDetails ? Visibility.Collapsed : Visibility.Visible;
        DetailsPane.Visibility = _narrowShowsDetails ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = Visibility.Visible;
    }

    private void BackClicked(object sender, RoutedEventArgs e)
    {
        _narrowShowsDetails = false;
        UpdateLayoutMode();
    }

    #endregion
}
