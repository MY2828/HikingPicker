namespace HikingPicker.Models;

/// <summary>图片来源。界面必须如实区分，尤其不能把意境示意图说成景区实景。</summary>
public enum PhotoKind
{
    /// <summary>用户放在 photos 目录里的照片，优先级最高。</summary>
    Local,

    /// <summary>联网检索到并缓存在本机的网络图片，版权归原作者。</summary>
    Online,

    /// <summary>程序内置的程序化风景插画，不是任何景区的照片。</summary>
    Backdrop
}

/// <summary>图集里的一张图。FilePath 恒为本地文件，UI 不直接访问网络。</summary>
public sealed class PhotoItem
{
    public string FilePath { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;

    /// <summary>来源说明，直接显示在图片下方。</summary>
    public string SourceText { get; init; } = string.Empty;

    /// <summary>角标文案，例如「网络图片」「意境示意图 · 非实景」。</summary>
    public string BadgeText => Kind switch
    {
        PhotoKind.Local => "本地照片",
        PhotoKind.Online => "网络图片",
        _ => "意境示意图 · 非实景"
    };

    public PhotoKind Kind { get; init; } = PhotoKind.Backdrop;

    /// <summary>是否可能呈现该景区真实景观（意境图明确不是）。</summary>
    public bool IsRealPhoto => Kind != PhotoKind.Backdrop;

    public string? SourceUrl { get; init; }
    public string? PageUrl { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public string ResolutionText => Width > 0 && Height > 0 ? $"{Width} × {Height}" : string.Empty;

    public string DetailText => string.Join("　·　", new[]
    {
        BadgeText,
        ResolutionText,
        string.IsNullOrWhiteSpace(SourceText) ? null : SourceText
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
}
