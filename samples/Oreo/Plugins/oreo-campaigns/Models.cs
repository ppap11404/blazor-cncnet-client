using System.Text.Json;

namespace Oreo.Campaigns;

internal sealed record Publication(string Author, string Version, int MinPlayer, string Requirements);
internal sealed record CampaignInfo(string Id, string Package, string Title, string Subtitle, int Season,
    int Stages, int Protocol, string Mode, Publication Publication)
{
    // Published before flow.json carried publication metadata. Recognize this
    // exact first-party release only, never third-party copies with the same ID.
    private bool IsPolarRelease => Package == "91cb219a9b6f83e6aac2975ce9b2989b890be24046db494d1aa189bd4d55905a";
    public string Author => !string.IsNullOrWhiteSpace(Publication.Author) ? Publication.Author :
        IsPolarRelease ? "Oreo" : "";
    public string Edition => !string.IsNullOrWhiteSpace(Publication.Version)
        ? Publication.Version : IsPolarRelease ? "2.0.0" : "修订 " + Package[..8].ToUpperInvariant();
}
internal sealed record Book(string File, CampaignInfo Info);
internal sealed record SlotInfo(string Slot, string Title, string Difficulty, int Cleared, int Total,
    int Credits, bool Running, bool Empty, string? Last, string? Error);
internal sealed record OpenReply(string Slot, SlotInfo[] Slots, State? State, bool HasArchive);
internal sealed record Mission(string Id, string Title, string Briefing, string Objective, string Volume,
    int Reward, bool Completed, bool Unlocked, bool Finale, string[] Requires, Condition[] When);
internal sealed record Condition(string Key, string Op, JsonElement Value);
internal sealed record Difficulty(string Id, string Title, string Description);
internal sealed record Equipment(string Id, string Kind, string Title, string Description, int Cost, bool CanBuy,
    bool Owned, bool Unlocked, bool Equipped, bool Active);
internal sealed record Receipt(string Stage, string Outcome, int Reward, bool FirstClear, string Reason);
internal sealed record Ending(string Id, string Title, string Description);
internal sealed record Variable(string Title, JsonElement Default);
internal sealed record State(string Slot, string Version, string Stage, string Difficulty, string ProjectRevision,
    string PlayLabel, bool Running, bool CanPlay, bool CanAdvance, bool CanRetry, string? Next,
    int Cleared, int Credits, bool Finished, Mission[] Stages, Difficulty[] Difficulties, Equipment[] Items,
    Dictionary<string, JsonElement> Story, Dictionary<string, Variable> StoryVariables,
    Ending? Ending, Receipt? Last)
{
    public Mission Selected => Stages.First(s => s.Id == Stage);
    public string NameOf(string id) => Stages.FirstOrDefault(s => s.Id == id)?.Title ?? id;
    public string VariableName(string id) => StoryVariables.GetValueOrDefault(id)?.Title ?? id;
}
