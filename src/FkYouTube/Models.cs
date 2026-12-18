using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FkYouTube;

public sealed record VideoItem
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    [JsonIgnore] internal bool NeedsLinkTitle { get; init; }
    public string Url { get; init; } = "";
    public string Channel { get; init; } = "";
    public string? Thumbnail { get; init; }
    public double? Duration { get; init; }
    public long? ViewCount { get; init; }
    [JsonConverter(typeof(PublicationFieldConverter))] public string? PublishedDate { get; init; }
    [JsonConverter(typeof(PublicationFieldConverter))] public string? PublishedText { get; init; }
    [JsonConverter(typeof(PublicationFieldConverter))] public string? UploadedDate { get; init; }
    public string Kind { get; init; } = "video";
    public string LiveStatus { get; init; } = "unknown";
    public bool MembersOnly { get; init; }
    public string? ChannelId { get; init; }
    public string? ChannelUrl { get; init; }
    public string? ChannelThumbnail { get; init; }
    [JsonIgnore] public bool CanOpenChannel=>Services.YouTubeService.TryChannelUrl(ChannelUrl,out _) ||
        Services.YouTubeService.TryChannelUrl("https://www.youtube.com/channel/"+ChannelId,out _);
    public Dictionary<string,string>? RecommendationActions { get; init; }
    [JsonIgnore] public bool CanNotInterested=>RecommendationActions?.ContainsKey("not_interested")==true;
    [JsonIgnore] public bool CanDontRecommendChannel=>RecommendationActions?.ContainsKey("dont_recommend_channel")==true;
    [JsonIgnore] public string? LocalDetail { get; init; }
    [JsonIgnore] public double LocalProgress { get; init; }
    [JsonIgnore] public string ChannelInitial => string.IsNullOrWhiteSpace(Channel)
        ? "–" : System.Globalization.StringInfo.GetNextTextElement(Channel.TrimStart()).ToUpperInvariant();
    [JsonIgnore] public string CardBadge => LiveStatus switch
    {
        "is_live" => "LIVE",
        "is_upcoming" => UiText.T("방송 예정", "Upcoming", "配信予定"),
        _ => DurationText
    };
    [JsonIgnore] public Func<string>? LocalDetailFactory { get; init; }
    [JsonIgnore] public string PublishedLabel => PublicationLabel(full: false);
    [JsonIgnore] public string DescriptionPublishedLabel => PublicationLabel(full: true);
    private string PublicationLabel(bool full)
    {
        if (Kind != "video" || LiveStatus is "is_live" or "is_upcoming" or "post_live") return "";
        var published = VideoPublication.ParseDate(PublishedDate);
        if (published is null && VideoPublication.RelativeLabel(PublishedText) is { Length: > 0 } age)
            return full ? UiText.F("{0} 게시", "Published {0}", "{0}に公開", age) : age;
        // Uploads may be made public days or weeks later.
        if ((published ?? VideoPublication.ParseDate(UploadedDate)) is not {} day) return "";
        if (!full) return UiText.F("{0:yyyy.MM.dd}", "{0:MMM d, yyyy}", "{0:yyyy/MM/dd}", day);
        return published.HasValue
            ? UiText.F("게시일 {0:yyyy년 M월 d일}", "Published {0:MMMM d, yyyy}", "公開日 {0:yyyy年M月d日}", day)
            : UiText.F("업로드일 {0:yyyy년 M월 d일}", "Uploaded {0:MMMM d, yyyy}", "アップロード日 {0:yyyy年M月d日}", day);
    }
    public string DurationText => Duration is > 0 ? FormatTime(Duration.Value) : Kind == "playlist" ? UiText.T("재생목록","Playlist","再生リスト") : Kind == "channel" ? UiText.T("채널","Channel","チャンネル") : "";
    public string DetailText => LocalDetailFactory?.Invoke() ?? LocalDetail ?? Channel + (ViewCount.HasValue ? UiText.F(" · 조회 {0:N0}회"," · {0:N0} views"," · {0:N0} 回視聴",ViewCount.Value) : "");
    public static string FormatTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds >= TimeSpan.MaxValue.TotalSeconds) return "";
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return seconds >= 3600 ? string.Format(UiText.Culture,"{0}:{1:00}:{2:00}",(long)time.TotalHours,time.Minutes,time.Seconds) : time.ToString(@"m\:ss",UiText.Culture);
    }
}

// Keep calendar dates separate from the relative text YouTube often supplies
// on cards. A relative age does not identify a particular calendar day.
internal static class VideoPublication
{
    internal static DateOnly? ParseDate(string? value, string format = "yyyy-MM-dd") =>
        DateOnly.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date.Year >= 2005 && (date <= DateOnly.FromDateTime(DateTime.UtcNow) || date <= DateOnly.FromDateTime(DateTime.Today)) ? date : null;

    internal static string? ReadDate(JsonElement source, string key, string format = "yyyy-MM-dd") =>
        ParseDate(Read(source, key), format)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string? Read(JsonElement source, string key)
    {
        if (!source.TryGetProperty(key, out var field) || field.ValueKind != JsonValueKind.String) return null;
        try { return field.GetString() is { Length: > 0 and <= 64 } value ? value : null; }
        catch (InvalidOperationException) { return null; }
    }

    // The worker normalizes the unit, without changing the account's region.
    internal static string RelativeLabel(string? age)
    {
        if (age is not { Length: > 0 and <= 64 }) return "";
        if (age == "just now") return UiText.T("방금", "just now", "たった今");
        if (age == "today") return UiText.T("오늘", "today", "今日");
        if (age == "yesterday") return UiText.T("어제", "yesterday", "昨日");
        var parts = age.Split(' ');
        if (parts.Length != 3 || parts[2] != "ago" ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count is < 1 or > 999) return "";
        return parts[1] switch
        {
            "second" or "seconds" => UiText.T($"{count}초 전", age, $"{count}秒前"),
            "minute" or "minutes" => UiText.T($"{count}분 전", age, $"{count}分前"),
            "hour" or "hours" => UiText.T($"{count}시간 전", age, $"{count}時間前"),
            "day" or "days" => UiText.T($"{count}일 전", age, $"{count}日前"),
            "week" or "weeks" => UiText.T($"{count}주 전", age, $"{count}週間前"),
            "month" or "months" => UiText.T($"{count}개월 전", age, $"{count}か月前"),
            "year" or "years" => UiText.T($"{count}년 전", age, $"{count}年前"),
            _ => ""
        };
    }
}

// A malformed optional field should not hide the rest of the feed.
internal sealed class PublicationFieldConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) { reader.Skip(); return null; }
        try { return reader.GetString() is { Length: > 0 and <= 64 } value ? value : null; }
        catch (InvalidOperationException) { return null; }
    }
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

public sealed record FeedFilter
{
    public string Id {get;init;}="";
    public string Label {get;init;}="";
    public bool Selected {get;init;}
}
public sealed record ChannelPageInfo
{
    public string Id {get;init;}="";
    public string Title {get;init;}="";
    public string Url {get;init;}="";
    public string? Thumbnail {get;init;}
    public string? Description {get;init;}
}
public sealed record FeedNavigationMetadata
{
    public string Title {get;init;}="";
    public string FilterKind {get;init;}="";
    public ChannelPageInfo? Channel {get;init;}
    public IReadOnlyList<FeedFilter> Filters {get;init;}=[];
}
public sealed record RelatedVideosResult(IReadOnlyList<VideoItem> Items,ChannelPageInfo? Channel,VideoRating? Rating=null,string? Description=null)
{
    internal string? PublishedDate { get; init; }
    internal string? PublishedText { get; init; }
    internal string? UploadedDate { get; init; }
}
public sealed record VideoRating(string VideoId,string Value,bool CanRate,bool Verified=false);
// Return YouTube Dislike values include estimates, rather than an official YouTube total.
public sealed record DislikeStats(string VideoId,long Likes,long Dislikes);

public sealed record CommentItem(string Author, string Text, long Likes, string? Parent);
public sealed record HistoryEntry(VideoItem Video, double Position, double Duration, DateTimeOffset UpdatedAt, string SyncStatus);
public sealed record YouTubeChannel
{
    public string Id {get;init;}="";
    public string Name {get;init;}="";
    public string Handle {get;init;}="";
    public bool IsSelected {get;init;}
    public string PageId {get;init;}="";
    public string DataSyncId {get;init;}="";
    public int AuthUser {get;init;}
    public string? SigninUrl {get;init;}
    public override string ToString()=>string.IsNullOrWhiteSpace(Handle)?Name:$"{Name} ({Handle})";
}
public sealed class AppSettings
{
    public const int CurrentHistorySyncPreferenceVersion = 1;
    public string UiLanguage { get; set; } = "ko";
    public string AuthMode { get; set; } = "guest";
    public string FirefoxProfile { get; set; } = "";
    public string AccountKey { get; set; } = "guest";
    public int MaxHeight { get; set; } = 0;
    public bool AudioOnly { get; set; }
    public bool ListFeed { get; set; }
    public bool AudioNormalizationEnabled { get; set; }
    public int QualityPreferenceVersion { get; set; } = 0;
    public int HistorySyncPreferenceVersion { get; set; } = 0;
    public bool SyncHistory { get; set; } = false;
    public bool HideMembersOnly { get; set; } = true;
    public bool AutoPlayNext { get; set; } = true;
    public bool Incognito { get; set; }
    public string SelectedChannelId { get; set; }="";
    public Dictionary<string,string> ChannelHistoryKeys { get; set; }=[];
    public double Volume { get; set; } = 70;
    public double LastAudibleVolume { get; set; } = 20;
    public double Speed { get; set; } = 1;
    public string PlaylistUrl { get; set; } = "";
}

public static class JsonDefaults
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = false };
}
