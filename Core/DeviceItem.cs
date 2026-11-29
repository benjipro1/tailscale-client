using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TailscaleClient.Core;

// One device in the device list. Items are updated in place on every NetMap update, so the
// list keeps its selection and scroll position, and the details pane keeps its ping running.
public partial class DeviceItem : ObservableObject
{
    public string Id { get; }

    private string _name = "";
    public string Name { get => _name; private set => SetProperty(ref _name, value); }

    private string _subtitle = "";
    public string Subtitle { get => _subtitle; private set => SetProperty(ref _subtitle, value); }

    private string _osIcon = "ms-appx:///Assets/Platforms/Unknown.png";
    public string OsIcon { get => _osIcon; private set => SetProperty(ref _osIcon, value); }

    private bool _isOnline;
    public bool IsOnline
    {
        get => _isOnline;
        private set
        {
            if (SetProperty(ref _isOnline, value))
            {
                OnPropertyChanged(nameof(IsOffline));
            }
        }
    }
    public bool IsOffline => !IsOnline;

    public bool IsSelf { get; private set; }

    public Types.PeerInfo Peer { get; private set; }
    public Types.User Owner { get; private set; }
    public string OwnerId => Peer?.UserID.ToString() ?? "";
    public bool IsTagged => Peer?.Tags?.Count > 0;

    public string HostName { get; private set; } = "";
    public string IPv4 { get; private set; }
    public string IPv6 { get; private set; }
    public string DNSName { get; private set; }

    private string[] _searchFields = [];

    public DeviceItem(string id)
    {
        Id = id;
    }

    public void Update(Types.PeerInfo peer, Dictionary<string, Types.User> users, bool isSelf)
    {
        Peer = peer;
        Owner = users != null && users.TryGetValue(peer.UserID.ToString(), out var owner) ? owner : null;
        IsSelf = isSelf;

        var dnsName = peer.DNSName?.TrimEnd('.') ?? "";
        DNSName = dnsName == "" ? null : dnsName;
        HostName = peer.HostName ?? "";

        var nickname = dnsName.Split('.')[0];
        Name = nickname == "" ? HostName : nickname;

        // A device may have only one of the two addresses.
        IPv4 = null;
        IPv6 = null;
        foreach (var ip in peer.TailscaleIPs ?? [])
        {
            if (ip.Contains(':'))
            {
                IPv6 ??= ip;
            }
            else
            {
                IPv4 ??= ip;
            }
        }

        var address = IPv4 ?? IPv6 ?? "No address";
        Subtitle = isSelf ? $"This device · {address}" : address;
        IsOnline = isSelf || peer.Online;
        OsIcon = "ms-appx:///Assets/Platforms/" + PlatformName(peer.OS) + ".png";

        // Only real values are searchable, never placeholders.
        var fields = new List<string> { Name, HostName };
        if (DNSName != null)
        {
            fields.Add(DNSName);
        }
        fields.AddRange(peer.TailscaleIPs ?? []);
        if (!string.IsNullOrEmpty(peer.OS))
        {
            fields.Add(peer.OS);
        }
        _searchFields = [.. fields];
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return true;
        }

        foreach (var field in _searchFields)
        {
            if (field.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static string PlatformName(string os) => os switch
    {
        "linux" => "Linux",
        "windows" => "Windows",
        "macOS" => "Apple",
        "iOS" => "Apple",
        "android" => "Android",
        _ => "Unknown",
    };
}
