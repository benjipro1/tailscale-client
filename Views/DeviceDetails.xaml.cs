using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using TailscaleClient.Assets;
using TailscaleClient.Core;
using Windows.ApplicationModel.DataTransfer;

namespace TailscaleClient.Views;

// The right-hand pane of the Devices page: everything known about one device, plus Ping.
public sealed partial class DeviceDetails : UserControl
{
    private const string GuestPicture = "ms-appx:///Assets/Misc/Guest.png";

    public DeviceDetails()
    {
        InitializeComponent();
    }

    public void ShowEmpty(string message)
    {
        EmptyText.Text = message;
        EmptyState.Visibility = Visibility.Visible;
        DetailsScroller.Visibility = Visibility.Collapsed;
        Ping.SetTarget(null);
    }

    // Called again on every NetMap update for the same device: pinging carries on
    // unless the device's address changed.
    public void Show(DeviceItem item)
    {
        EmptyState.Visibility = Visibility.Collapsed;
        DetailsScroller.Visibility = Visibility.Visible;

        NameText.Text = item.Name;
        OsIconImage.UriSource = new Uri(item.OsIcon);
        OnlineDot.Visibility = item.IsOnline ? Visibility.Visible : Visibility.Collapsed;
        OfflineDot.Visibility = item.IsOnline ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Text = StatusFor(item);

        // Tagged devices belong to their tags, which are listed below instead.
        OwnerPanel.Visibility = item.IsTagged || item.Owner == null ? Visibility.Collapsed : Visibility.Visible;
        if (item.Owner != null)
        {
            OwnerText.Text = item.Owner.DisplayName;
            ToolTipService.SetToolTip(OwnerPanel, $"Owned by {item.Owner.DisplayName} ({item.Owner.LoginName})");
            var picture = Uri.TryCreate(item.Owner.ProfilePicURL, UriKind.Absolute, out var uri) ? uri : new Uri(GuestPicture);
            if (OwnerPicture.UriSource != picture)
            {
                OwnerPicture.UriSource = picture;
            }
        }

        BuildTags(item);
        BuildAddressRows(item);
        BuildDeviceRows(item);

        // Pinging this device from itself says nothing about the network.
        PingSection.Visibility = item.IsSelf ? Visibility.Collapsed : Visibility.Visible;
        Ping.SetTarget(item.IsSelf ? null : item.IPv4 ?? item.IPv6);
    }

    public void StartPing()
    {
        Ping.Start();
        PingSection.StartBringIntoView();
    }

    #region Content

    private static string StatusFor(DeviceItem item)
    {
        var peer = item.Peer;
        if (item.IsSelf)
        {
            return "This device";
        }
        if (peer.Online)
        {
            return "Online";
        }
        // Devices that never connected report the Unix epoch.
        if (peer.LastSeen.Year < 2010)
        {
            return "Never connected";
        }
        return $"Last seen {FormatAgo(peer.LastSeen)}";
    }

    private void BuildTags(DeviceItem item)
    {
        var peer = item.Peer;
        TagSection.Children.Clear();

        if (peer.KeyExpiry != DateTime.MinValue)
        {
            var days = (int)Math.Ceiling((peer.KeyExpiry - DateTime.Now).TotalDays);
            if (days <= 14)
            {
                var text = days switch
                {
                    < 0 => "Key expired",
                    0 => "Key expiring today",
                    1 => "Key expires in 1 day",
                    _ => $"Key expires in {days} days",
                };
                var color = days <= 0 ? Windows.UI.Color.FromArgb(255, 255, 0, 0) : Windows.UI.Color.FromArgb(255, 255, 150, 0);
                TagSection.Children.Add(new FeatureTag(text, "To refresh the key, reauthenticate on the device.", color));
            }
        }

        var online = item.IsSelf || peer.Online;
        if (online && peer.sshHostKeys != null)
        {
            TagSection.Children.Add(new FeatureTag("SSH", "Tailscale SSH is enabled on this device.",
                                                   Windows.UI.Color.FromArgb(255, 0, 255, 0)));
        }
        if (online && peer.PrimaryRoutes?.Count > 0)
        {
            TagSection.Children.Add(new FeatureTag("Subnets", "This device exposes subnet routes.",
                                                   Windows.UI.Color.FromArgb(255, 0, 200, 255)));
        }
        if (online && peer.ExitNodeOption)
        {
            TagSection.Children.Add(new FeatureTag("Exit node", "This device is offering to be an exit node.",
                                                   Windows.UI.Color.FromArgb(255, 0, 200, 255)));
        }
        if (item.IsTagged)
        {
            foreach (var tag in peer.Tags)
            {
                TagSection.Children.Add(new FeatureTag(tag, "ACL tag: the device belongs to this tag, not to a user."));
            }
        }

        TagSection.Visibility = TagSection.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildAddressRows(DeviceItem item)
    {
        var rows = new List<(string, string, bool)>
        {
            ("Tailscale IPv4", item.IPv4 ?? "None", item.IPv4 != null),
            ("Tailscale IPv6", item.IPv6 ?? "None", item.IPv6 != null),
            ("MagicDNS name", item.DNSName ?? "None", item.DNSName != null),
        };
        FillRows(AddressRows, rows);
    }

    private void BuildDeviceRows(DeviceItem item)
    {
        var peer = item.Peer;
        var rows = new List<(string, string, bool)>();

        if (item.HostName != "" && item.HostName != item.Name)
        {
            rows.Add(("Hostname", item.HostName, true));
        }
        rows.Add(("Operating system", OSName(peer.OS), false));

        if (item.IsTagged)
        {
            rows.Add(("Tags", string.Join(", ", peer.Tags), false));
        }
        else if (item.Owner != null)
        {
            rows.Add(("Owner", $"{item.Owner.DisplayName} ({item.Owner.LoginName})", false));
        }

        if (!item.IsSelf && peer.Online)
        {
            rows.Add(("Connection", ConnectionFor(peer), false));
        }
        if (!item.IsSelf && (peer.RxBytes > 0 || peer.TxBytes > 0))
        {
            rows.Add(("Traffic", $"{FormatBytes(peer.RxBytes)} received · {FormatBytes(peer.TxBytes)} sent", false));
        }
        if (peer.PrimaryRoutes?.Count > 0)
        {
            rows.Add(("Subnet routes", string.Join("\n", peer.PrimaryRoutes), true));
        }
        if (peer.ExitNode)
        {
            rows.Add(("Exit node", "In use by this device", false));
        }
        else if (peer.ExitNodeOption)
        {
            rows.Add(("Exit node", "Offered", false));
        }

        rows.Add(("Key expiry", peer.KeyExpiry == DateTime.MinValue
            ? "Disabled"
            : $"{peer.KeyExpiry.ToLocalTime():g} ({FormatRelative(peer.KeyExpiry)})", false));
        if (peer.Created.Year > 2010)
        {
            rows.Add(("Added to tailnet", peer.Created.ToLocalTime().ToString("D"), false));
        }

        FillRows(DeviceRows, rows);
    }

    private void FillRows(StackPanel panel, List<(string Label, string Value, bool Copyable)> rows)
    {
        panel.Children.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var (label, value, copyable) = rows[i];
            var row = new Grid
            {
                Padding = new Thickness(16, copyable ? 6 : 11, 8, copyable ? 6 : 11),
                ColumnSpacing = 12,
                BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0),
                // Styles with ThemeResource setters follow this control's theme;
                // brushes looked up in code would not.
                Style = (Style)Resources["DetailRow"],
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });

            var valueText = new TextBlock
            {
                Text = value,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Resources["DetailValue"],
            };
            Grid.SetColumn(valueText, 1);
            row.Children.Add(valueText);

            if (copyable)
            {
                var copy = new Button
                {
                    Content = new FontIcon { Glyph = "", FontSize = 14 },
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = value,
                };
                ToolTipService.SetToolTip(copy, $"Copy {label}");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copy, $"Copy {label}");
                copy.Click += CopyClicked;
                Grid.SetColumn(copy, 2);
                row.Children.Add(copy);
            }

            panel.Children.Add(row);
        }
    }

    private void CopyClicked(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var data = new DataPackage();
        data.SetText((string)button.Tag);
        Clipboard.SetContent(data);

        var flyout = new Flyout { Content = new TextBlock { Text = "Copied to clipboard" } };
        flyout.ShowAt(button);
        _ = System.Threading.Tasks.Task.Delay(1200).ContinueWith(_ => DispatcherQueue.TryEnqueue(flyout.Hide));
    }

    #endregion

    #region Formatting

    private static string ConnectionFor(Types.PeerInfo peer)
    {
        if (!string.IsNullOrEmpty(peer.CurAddr))
        {
            return $"Direct · {peer.CurAddr}";
        }
        if (!string.IsNullOrEmpty(peer.Relay))
        {
            return peer.Active ? $"Relayed via DERP ({peer.Relay})" : $"Idle · home relay {peer.Relay}";
        }
        return "Idle";
    }

    private static string OSName(string os) => os switch
    {
        "linux" => "Linux",
        "windows" => "Windows",
        "android" => "Android",
        null or "" => "Unknown",
        _ => os,
    };

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    private static string FormatAgo(DateTime time)
    {
        var span = DateTime.Now - time.ToLocalTime();
        return span.TotalMinutes switch
        {
            < 1 => "just now",
            < 60 => $"{(int)span.TotalMinutes} min ago",
            < 60 * 24 => $"{(int)span.TotalHours} h ago",
            < 60 * 24 * 60 => $"{(int)span.TotalDays} days ago",
            _ => time.ToLocalTime().ToString("d"),
        };
    }

    private static string FormatRelative(DateTime time)
    {
        var days = (int)Math.Floor(Math.Abs((time - DateTime.Now).TotalDays));
        if (time < DateTime.Now)
        {
            return days == 0 ? "expired today" : days == 1 ? "expired yesterday" : $"expired {days} days ago";
        }
        return days == 0 ? "today" : days == 1 ? "in 1 day" : $"in {days} days";
    }

    #endregion
}
