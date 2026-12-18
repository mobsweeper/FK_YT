"""Read-only channel and video metadata helpers. Never resolve a video or URL."""
from collections import deque
from collections.abc import Mapping
import datetime as dt
import re
import urllib.parse

CHANNEL_ID = re.compile(r"UC[A-Za-z0-9_-]{22}\Z")


def at(value, *keys):
    for key in keys:
        value = value.get(key) if isinstance(value, Mapping) else None
    return value


_MONTHS = {name: index for index, name in enumerate(
    "January February March April May June July August September October November December".split(), 1)}
_MONTHS.update({name[:3]: index for name, index in _MONTHS.items()})
_UNITS = {"s": "second", "m": "minute", "h": "hour", "d": "day", "w": "week", "mo": "month", "y": "year",
          "sec": "second", "min": "minute", "hr": "hour", "wk": "week", "mth": "month", "yr": "year",
          "초": "second", "분": "minute", "시간": "hour", "일": "day", "주": "week", "개월": "month", "년": "year",
          "秒": "second", "分": "minute", "時間": "hour", "日": "day", "週間": "week",
          "か月": "month", "ヶ月": "month", "年": "year"}
_SHORT_TIMES = {"방금": "just now", "어제": "yesterday", "오늘": "today", "昨日": "yesterday", "今日": "today",
                "just now": "just now", "yesterday": "yesterday", "today": "today"}


def _date_text(value):
    if isinstance(value, Mapping):
        runs = value.get("runs")
        value = value.get("simpleText") or value.get("content")
        if not value and isinstance(runs, list) and 0 < len(runs) <= 8:
            parts = [at(run, "text") for run in runs]
            if all(isinstance(part, str) and len(part) <= 64 for part in parts):
                value = "".join(parts)
    if isinstance(value, str) and len(value) <= 64:
        return " ".join(value.split())
    return ""


def _relative_time(text):
    # Send only canonical units so the client can localize even abbreviated WEB labels.
    if not text:
        return None
    text = re.sub(r"^(?:streamed(?: live)?|premiered|published|uploaded) ", "", text.lower())
    if text in _SHORT_TIMES:
        return _SHORT_TIMES[text]
    match = (re.fullmatch(r"([0-9]{1,3}|an?) (second|minute|hour|day|week|month|year)s? ago", text)
             or re.fullmatch(r"([0-9]{1,3}) ?(s|m|h|d|w|y) ago", text)
             or re.fullmatch(r"([0-9]{1,3}) ?(sec|min|hr|wk|mo|mth|yr)s?\.? ago", text)
             or re.fullmatch(r"([0-9]{1,3}) ?(초|분|시간|일|주|개월|년) ?전(?:에? (?:실시간 스트리밍됨|최초 공개))?", text)
             or re.fullmatch(r"([0-9]{1,3}) ?(秒|分|時間|日|週間|か月|ヶ月|年)前(?:に(?:ライブ配信|プレミア公開))?", text))
    if not match:
        return None
    count = 1 if match[1] in ("a", "an") else int(match[1])
    unit = _UNITS.get(match[2], match[2])
    if count:
        return f"{count} {unit}{'s' if count > 1 else ''} ago"


def _calendar_fields(text, key, keep_offset):
    """Return None for an unknown format. A future date also rules out the upload fallback."""
    # WEB uses English month names by default. Avoid the machine's locale and
    # ambiguous numeric month/day ordering. Preserve the supplied calendar day.
    text = re.sub(r"^(?:Streamed live on|Premiered(?: on)?|Published on|최초 공개:|실시간 스트리밍 시작일:) ",
                  "", text, flags=re.IGNORECASE)
    try:
        if re.fullmatch(r"[0-9]{8}|[0-9]{4}-[0-9]{2}-[0-9]{2}", text):
            date = dt.date.fromisoformat(text)
        elif re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
                          r"(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:[0-5][0-9])", text):
            stamp = dt.datetime.fromisoformat(text)
            if stamp.year < 2005:
                return None
            if stamp > dt.datetime.now(dt.UTC):
                return {}
            # Keep the offset until the last normalization. An already elapsed
            # instant can fall on tomorrow's calendar day in its source zone.
            return {key: text if keep_offset else stamp.date().isoformat()}
        elif match := re.fullmatch(r"([0-9]{4})\. ?([0-9]{1,2})\. ?([0-9]{1,2})\.?", text):
            date = dt.date(*map(int, match.groups()))
        elif match := (re.fullmatch(r"([0-9]{4})년 ?([0-9]{1,2})월 ?([0-9]{1,2})일", text)
                       or re.fullmatch(r"([0-9]{4})年([0-9]{1,2})月([0-9]{1,2})日", text)):
            date = dt.date(*map(int, match.groups()))
        elif match := re.fullmatch(r"([a-zA-Z]{3,9}) ([0-9]{1,2}), ([0-9]{4})", text):
            date = dt.date(int(match[3]), _MONTHS.get(match[1].title(), 0), int(match[2]))
        else:
            return None
    except ValueError:
        return None
    if date.year >= 2005:
        today = max(dt.date.today(), dt.datetime.now(dt.UTC).date())
        return {key: date.isoformat()} if date <= today else {}


def publication_fields(*sources, texts=(), keep_offset=False):
    """Prefer a public date or label over an upload. Never extrapolate a date
    from relative text, flat timestamp estimates or a scheduled release."""
    sources = [source for source in sources if isinstance(source, Mapping)]
    if any(source.get("live_status") in ("is_upcoming", "is_live")
           or source.get("isUpcoming") or source.get("isLive") or source.get("is_live")
           or at(source, "liveBroadcastDetails", "isLiveNow")
           or source.get("upcomingEventData") is not None for source in sources):
        return {}
    relative = ""
    fields = ("publishDate", "publish_date", "publishedDate", "publishedTimeText", "publishedText")
    values = [source[key] for source in sources for key in fields if key in source]
    values.extend(texts)
    for value in values:
        text = _date_text(value)
        if not text:
            continue
        if label := _relative_time(text):
            relative = relative or label
        elif (date := _calendar_fields(text, "publishedDate", keep_offset)) is not None:
            return date
    if relative:
        return {"publishedText": relative}
    for source in sources:
        for key in ("uploadedDate", "upload_date", "uploadDate"):
            text = _date_text(source.get(key))
            if text and (date := _calendar_fields(text, "uploadedDate", keep_offset)) is not None:
                return date
    return {}


def _card_times(renderer, video_id):
    # Playlist videoInfo can combine a view count and a relative time.
    info = _date_text(renderer.get("videoInfo"))
    if info:
        yield info.rsplit("•", 1)[-1]
    reel = at(renderer, "navigationEndpoint", "reelWatchEndpoint")
    if at(reel, "videoId") == video_id:
        yield at(reel, "overlay", "reelPlayerOverlayRenderer", "reelPlayerHeaderSupportedRenderers",
                 "reelPlayerHeaderRenderer", "timestampText")
    # Only the trailing time part on a video lockup can qualify. Do not read
    # bylines, badges, accessible titles, menus or nested recommendations.
    if renderer.get("contentType") != "LOCKUP_CONTENT_TYPE_VIDEO":
        return
    rows = at(renderer, "metadata", "lockupMetadataViewModel", "metadata", "contentMetadataViewModel", "metadataRows")
    if isinstance(rows, list):
        for index, row in enumerate(rows[:8]):
            parts = at(row, "metadataParts")
            if not isinstance(parts, list) or not parts or len(parts) > 8:
                continue
            if at(parts[-1], "text", "commandRuns"):
                continue
            if index == 0 and len(parts) == 1 and len(rows) > 1:
                continue  # byline above the video stats
            # The time part itself has an accessible label even when views
            # are hidden. Older cards only have a views + time pair.
            label = _relative_time(_date_text(at(parts[-1], "accessibilityLabel")))
            if not label:
                views = _date_text(at(parts[-2], "text")) if len(parts) > 1 else ""
                if not re.search(r"\bviews?$|^조회수 |回視聴$|^視聴回数 ", views, re.IGNORECASE):
                    continue
            yield _relative_time(_date_text(at(parts[-1], "text"))) or label


def channel_url(value=None, channel_id=None):
    if isinstance(channel_id, str) and CHANNEL_ID.fullmatch(channel_id):
        return "https://www.youtube.com/channel/" + channel_id + "/videos"
    if not isinstance(value, str) or len(value) > 4096 or "\\" in value or any(c.isspace() or ord(c) < 32 for c in value):
        return ""
    if value.startswith("/") and not value.startswith("//"):
        value = "https://www.youtube.com" + value
    try:
        uri = urllib.parse.urlsplit(value)
        if uri.scheme != "https" or uri.hostname not in ("youtube.com", "www.youtube.com", "m.youtube.com") or uri.port not in (None, 443) or uri.username or uri.password:
            return ""
        parts = uri.path.strip("/").split("/")
        size = 1 if parts[0].startswith("@") else 2
        if len(parts) not in (size, size + 1) or len(parts) > size and parts[-1] not in ("videos", "shorts", "streams", "playlists"):
            return ""
        name = urllib.parse.unquote(parts[0][1:] if size == 1 else parts[1])
        if not name or len(name) > 128 or any(c.isspace() or ord(c) < 32 or c in "/\\?#" for c in name):
            return ""
        if size == 2 and not (parts[0] in ("c", "user") or parts[0] == "channel" and CHANNEL_ID.fullmatch(name)):
            return ""
        return "https://www.youtube.com/" + "/".join(parts[:size]) + "/videos"
    except (ValueError, IndexError):
        return ""


def thumbnail_candidate(value):
    """Return a permitted HTTPS CDN URL and whether it was originally secure."""
    if (not isinstance(value, str) or not value or len(value) > 4096 or "\\" in value
            or any(character.isspace() or ord(character) < 32 for character in value)):
        return None
    try:
        parsed = urllib.parse.urlsplit(value)
        if (parsed.scheme not in ("https", "http") or parsed.username is not None
                or parsed.password is not None or not parsed.hostname
                or not parsed.hostname.endswith((".ytimg.com", ".ggpht.com", ".googleusercontent.com"))
                or parsed.port not in (None, 443 if parsed.scheme == "https" else 80)):
            return None
    except ValueError:
        return None
    if parsed.scheme == "https":
        return value, True
    # Match ThumbnailCache's HTTPS CDN policy. Only known legacy CDN URLs can
    # be upgraded; userinfo, unusual ports and arbitrary hosts never qualify.
    return urllib.parse.urlunsplit(("https", parsed.hostname, parsed.path, parsed.query, parsed.fragment)), False


def avatar_url(value):
    # Walk only the chosen avatar subtree, never arbitrary page/video thumbnails.
    pending = deque([(value, 0)])
    legacy = ""
    for _ in range(128):
        if not pending:
            break
        item, depth = pending.popleft()
        if depth > 8:
            continue
        if isinstance(item, Mapping):
            candidate = thumbnail_candidate(item.get("url"))
            if candidate is not None:
                if candidate[1]:
                    return candidate[0]
                legacy = legacy or candidate[0]
            pending.extend((v, depth + 1) for v in list(item.values())[:16] if isinstance(v, (Mapping, list)))
        elif isinstance(item, list):
            pending.extend((v, depth + 1) for v in item[:16])
    return legacy


def renderer_channel(renderer):
    if not isinstance(renderer, Mapping):
        return {}
    browse, title = {}, ""
    for key in ("shortBylineText", "longBylineText", "ownerText", "title"):
        runs = at(renderer, key, "runs")
        if not isinstance(runs, list):
            continue
        for run in runs[:8]:
            endpoint = at(run, "navigationEndpoint", "browseEndpoint")
            if isinstance(endpoint, Mapping) and channel_url(endpoint.get("canonicalBaseUrl"), endpoint.get("browseId")):
                browse = endpoint
                title = run.get("text", "")
                break
        if browse:
            break
    avatar = at(renderer, "channelThumbnailSupportedRenderers", "channelThumbnailWithLinkRenderer")
    if not isinstance(avatar, Mapping):
        avatar = at(renderer, "metadata", "lockupMetadataViewModel", "image", "decoratedAvatarViewModel")
    avatar_endpoint = at(avatar, "navigationEndpoint", "browseEndpoint") or at(avatar, "rendererContext", "commandContext", "onTap", "innertubeCommand", "browseEndpoint")
    if isinstance(avatar_endpoint, Mapping) and not browse:
        browse = avatar_endpoint
        rows = at(renderer, "metadata", "lockupMetadataViewModel", "metadata", "contentMetadataViewModel", "metadataRows")
        if isinstance(rows, list) and rows:
            parts = at(rows[0], "metadataParts")
            if isinstance(parts, list) and parts:
                title = at(parts[0], "text", "content") or ""
    url = channel_url(browse.get("canonicalBaseUrl"), browse.get("browseId"))
    result = {"channel_url": url} if url else {}
    identifier = browse.get("browseId")
    if isinstance(identifier, str) and CHANNEL_ID.fullmatch(identifier):
        result["channel_id"] = identifier
    if isinstance(title, str) and title:
        result["channel"] = title[:512]
    byline_id = browse.get("browseId")
    avatar_id = avatar_endpoint.get("browseId") if isinstance(avatar_endpoint, Mapping) else None
    thumbnail = "" if byline_id and avatar_id and byline_id != avatar_id else avatar_url(avatar)
    if thumbnail:
        result["channel_thumbnail"] = thumbnail
    return result


def enrich_entry(entry, renderer, *, include_channel=True):
    if not isinstance(entry, Mapping):
        return entry
    metadata = renderer_channel(renderer) if include_channel else {}
    if metadata.get("channel_id") and entry.get("channel_id") and metadata["channel_id"] != entry["channel_id"]:
        return entry
    video_id = entry.get("id")
    if (video_id and isinstance(renderer, Mapping)
            and (renderer.get("videoId") == video_id or
                 renderer.get("contentType") == "LOCKUP_CONTENT_TYPE_VIDEO" and renderer.get("contentId") == video_id)):
        metadata.update(publication_fields(renderer, entry, texts=_card_times(renderer, video_id), keep_offset=True))
    return {**metadata, **{key: value for key, value in entry.items() if value is not None and value != ""}}


def watch_owner(response):
    contents = at(response, "contents", "twoColumnWatchNextResults", "results", "results", "contents")
    if not isinstance(contents, list):
        return None
    for item in contents[:32]:
        owner = at(item, "videoSecondaryInfoRenderer", "owner", "videoOwnerRenderer")
        if not isinstance(owner, Mapping):
            continue
        browse = at(owner, "navigationEndpoint", "browseEndpoint")
        if not isinstance(browse, Mapping):
            continue
        url = channel_url(browse.get("canonicalBaseUrl"), browse.get("browseId"))
        if not url:
            continue
        runs = at(owner, "title", "runs")
        title = "".join(run.get("text", "") for run in runs[:8]
                        if isinstance(run, Mapping) and isinstance(run.get("text"), str)) if isinstance(runs, list) else ""
        return {"id": browse.get("browseId", ""), "url": url, "title": title[:512], "thumbnail": avatar_url(owner.get("thumbnail"))}
    return None
