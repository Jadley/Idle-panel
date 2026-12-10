import Foundation

struct LiveContinuity {
    private static let offlineConfirmation: TimeInterval = 60
    private var offlineSince: TimeInterval?
    private var lastChoice: String?

    mutating func retainedChannel(_ channel: String, choice: String, status: Bool?, playing: Bool,
                                  manualTargetAvailable: Bool, now: TimeInterval) -> String {
        let manualChange = lastChoice != nil && lastChoice != choice && manualTargetAvailable
        lastChoice = choice
        guard !channel.isEmpty, choice != "off", !manualChange else { return "" }
        if status != false || playing {
            offlineSince = nil
            return channel
        }
        let start = offlineSince ?? now
        offlineSince = start
        return now - start >= Self.offlineConfirmation ? "" : channel
    }

    mutating func channelChanged() {
        offlineSince = nil
    }
}

struct LiveViewerSelection: Codable, Equatable {
    struct Player: Codable, Equatable {
        var index = 0
        var channel = ""

        func index(in channels: [String]) -> Int {
            if !channel.isEmpty, let found = channels.firstIndex(of: channel) { return found }
            return (0...1).contains(index) ? index : 0
        }
    }

    private(set) var site = "twitch"
    private var twitch = Player()
    private var kick = Player()

    func player(for site: String) -> Player {
        site == "kick" ? kick : twitch
    }

    mutating func remember(site: String, index: Int, channel: String) {
        self.site = site
        let previous = player(for: site)
        let name = channel.isEmpty && previous.index == index ? previous.channel : channel
        let player = Player(index: index, channel: name)
        if site == "kick" { kick = player } else { twitch = player }
    }

    static func load(from defaults: UserDefaults, profile: Int) -> Self {
        guard let data = defaults.data(forKey: "lives.view.\(profile)"),
              let saved = try? JSONDecoder().decode(Self.self, from: data),
              ["twitch", "kick"].contains(saved.site) else { return Self() }
        return saved
    }

    func save(to defaults: UserDefaults, profile: Int) {
        if let data = try? JSONEncoder().encode(self) { defaults.set(data, forKey: "lives.view.\(profile)") }
    }
}
