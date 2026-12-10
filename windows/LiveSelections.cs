using System;
using System.Collections.Generic;

namespace PainelPokeIdle;

internal sealed class LiveContinuity
{
    private const double OfflineConfirmationSeconds = 60;
    private double? offlineSince;
    private string lastChoice;

    public string RetainedChannel(string channel, string choice, bool? status, bool playing,
        bool manualTargetAvailable, double now)
    {
        bool manualChange = lastChoice != null && lastChoice != choice && manualTargetAvailable;
        lastChoice = choice;
        if (string.IsNullOrEmpty(channel) || choice == "off" || manualChange) return "";
        if (status != false || playing)
        {
            offlineSince = null;
            return channel;
        }

        offlineSince ??= now;
        return now - offlineSince.Value >= OfflineConfirmationSeconds ? "" : channel;
    }

    public void ChannelChanged() => offlineSince = null;
}

public sealed class LiveViewerSelection
{
    public sealed class Player
    {
        public int Index { get; set; }
        public string Channel { get; set; } = "";

        internal int ResolveIndex(IReadOnlyList<string> channels)
        {
            if (!string.IsNullOrEmpty(Channel))
                for (int i = 0; i < channels.Count; i++)
                    if (string.Equals(channels[i], Channel, StringComparison.OrdinalIgnoreCase)) return i;
            return Index >= 0 && Index <= 1 ? Index : 0;
        }
    }

    public string Site { get; set; } = "twitch";
    public Player Twitch { get; set; } = new Player();
    public Player Kick { get; set; } = new Player();

    internal Player ForSite(string site) => site == "kick" ? (Kick ??= new Player()) : (Twitch ??= new Player());

    internal bool Remember(string site, int index, string channel)
    {
        var player = ForSite(site);
        string name = string.IsNullOrEmpty(channel) && player.Index == index ? player.Channel : channel;
        if (Site == site && player.Index == index && player.Channel == name) return false;
        Site = site;
        player.Index = index;
        player.Channel = name;
        return true;
    }
}
