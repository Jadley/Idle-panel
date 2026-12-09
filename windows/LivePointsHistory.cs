using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace PainelPokeIdle;

internal sealed class LivePointsHistory
{
    [DataContract]
    public sealed class Change
    {
        [DataMember(IsRequired = true)]
        public int profile { get; set; }
        [DataMember(IsRequired = true)]
        public string site { get; set; }
        [DataMember(IsRequired = true)]
        public string channel { get; set; }
        [DataMember(IsRequired = true)]
        public int previous { get; set; }
        [DataMember(IsRequired = true)]
        public int balance { get; set; }
        [DataMember(IsRequired = true)]
        public long timestamp { get; set; }
    }

    private readonly string file;
    private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(List<Change>));
    private readonly Dictionary<(int profile, string site, string channel), (int value, long timestamp)> balances =
        new Dictionary<(int, string, string), (int, long)>();
    private readonly List<Change> changes = new List<Change>();
    private readonly bool loadFailed;
    private bool dirty;
    public bool SaveFailed { get; private set; }

    public LivePointsHistory(string file)
    {
        this.file = file;
        if (!File.Exists(file)) return;
        try
        {
            using var stream = File.OpenRead(file);
            var loaded = (List<Change>)serializer.ReadObject(stream);
            if (loaded == null || loaded.Any(c => c == null)) throw new InvalidDataException();
            changes = loaded;
        }
        catch
        {
            loadFailed = true;
            SaveFailed = true;
        }
    }

    public void ResetSession(int profile, string site)
    {
        foreach (var key in balances.Keys.Where(k => k.profile == profile && k.site == site).ToArray())
            balances.Remove(key);
    }

    public (int value, long timestamp)? Observe(int profile, string site, string channel, int? confirmed)
    {
        var key = (profile, site, channel.ToLowerInvariant());
        bool hadPrevious = balances.TryGetValue(key, out var previous);
        if (!confirmed.HasValue || confirmed.Value < 0)
            return hadPrevious ? previous : ((int value, long timestamp)?)null;

        var current = (value: confirmed.Value, timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        balances[key] = current;
        if (hadPrevious && previous.value != current.value)
        {
            changes.Add(new Change
            {
                profile = profile, site = site, channel = key.Item3, previous = previous.value,
                balance = current.value, timestamp = current.timestamp
            });
            if (changes.Count(c => c.profile == profile) > 500)
                changes.RemoveAt(changes.FindIndex(c => c.profile == profile));
            dirty = true;
        }
        return current;
    }

    public void Save()
    {
        if (!dirty || loadFailed) return;
        string temp = file + ".tmp";
        try
        {
            using (var stream = File.Create(temp)) serializer.WriteObject(stream, changes);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
            dirty = false;
            SaveFailed = false;
        }
        catch { SaveFailed = true; }
    }

    public object[] ForProfile(int profile) => changes.Where(c => c.profile == profile).Reverse()
        .Select(c => (object)new { c.site, c.channel, c.previous, c.balance, c.timestamp }).ToArray();
}
