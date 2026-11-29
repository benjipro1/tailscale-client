using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TailscaleClient.Core;
using Windows.System;

namespace TailscaleClient.Views;

public sealed partial class Home : Page, INotifyPropertyChanged
{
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

    private void UpdateUI()
    {
        _status = API.GetStatus();
        _profile = API.GetCurrentUser();

        MyDevice.Children.Clear();
        OtherDevices.Children.Clear();

        UserID = _status.Self.UserID.ToString();

        // A tagged device belongs to its tags, not to a user, so "owned" would match nothing.
        var isTagged = _status.Self.Tags?.Count > 0;
        OwnedOnly.IsEnabled = !isTagged;
        if (isTagged)
        {
            OwnedOnly.IsChecked = false;
        }
        ToolTipService.SetToolTip(OwnedOnlyWrapper, isTagged ? "This device is tagged, so it has no owner." : null);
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

            MyDevice.Children.Add(new Assets.DeviceCard());
            ApplyFilters();
            return;
        }

        AmIConnected = "Connected as";

        MyDevice.Children.Add(new Assets.DeviceCard(_status.Self, _status.User, UserID, isSelf: true));

        foreach ((_, var device) in _status?.Peer ?? [])
        {
            OtherDevices.Children.Add(new Assets.DeviceCard(device, _status.User, UserID));
        }

        // Cards are recreated on every update, so filters must be reapplied.
        ApplyFilters();
    }

    public Home()
    {
        InitializeComponent();

        Messaging.Instance.MessageReceived += (sender, e) =>
        {
            if (e.Kind == Messaging.MessageKind.IPNBusUpdate && (e.Key == "NetMap" || e.Key == "State"))
            {
                DispatcherQueue.TryEnqueue(() => { UpdateUI(); });
            }
            else if (e.Kind == Messaging.MessageKind.ProfileSwitch)
            {
                // A different tailnet makes the previous search meaningless.
                DispatcherQueue.TryEnqueue(() => { SearchBox.Text = ""; UpdateUI(); });
            }
        };

        UpdateUI();
    }

    private void ApplyFilters()
    {
        var query = SearchBox.Text.Trim();
        var ownedOnly = OwnedOnly.IsChecked == true;
        var anyVisible = false;

        foreach (var child in OtherDevices.Children)
        {
            if (child is Assets.DeviceCard device)
            {
                if ((!ownedOnly || device.OwnedBy == UserID) && device.Matches(query))
                {
                    device.Show();
                    anyVisible = true;
                }
                else
                {
                    device.Hide();
                }
            }
        }

        var noResults = query != "" && OtherDevices.Children.Count > 0 && !anyVisible;
        NoResults.Visibility = noResults ? Visibility.Visible : Visibility.Collapsed;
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
}
