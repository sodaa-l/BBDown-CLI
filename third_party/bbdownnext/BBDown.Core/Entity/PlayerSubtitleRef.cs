namespace BBDown.Core.Entity;

/// <summary>
/// 播放器接口下发的字幕条目：语言标签、下载地址与原始轨道元数据
/// （本仓库补丁：保留 id / lan_doc / is_lock / author_mid / type / id_str / ai_* 字段，
/// 供 CLI 精确按轨道/语言选择与输出元数据；旧的两参数构造保持兼容）
/// </summary>
public readonly record struct PlayerSubtitleRef(
    string Lan,
    string Url,
    long Id = 0,
    string LanDoc = "",
    bool IsLock = false,
    long AuthorMid = 0,
    int Type = 0,
    string IdStr = "",
    int AiType = 0,
    int AiStatus = 0)
{
    /// <summary>是否 AI 字幕（lan 以 ai- 开头或接口 type=1）。</summary>
    public bool IsAi => Lan.StartsWith("ai-", System.StringComparison.OrdinalIgnoreCase) || Type == 1;
}
