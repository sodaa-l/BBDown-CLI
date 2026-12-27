using System.Text;

namespace BbdownCli;

internal sealed record SkillReference(string Name, string Content);

internal sealed record BuiltinSkill(string Id, string Summary, string Content, IReadOnlyList<SkillReference> References);

/// <summary>
/// 内置 Agent 使用指南：内容来自仓库 skill-data/core，通过 csproj 作为嵌入资源随单文件/AOT 二进制发布，
/// 因此输出始终与当前安装的 CLI 版本一致，且读取过程不触碰网络、Cookie 或文件系统。
/// </summary>
internal static class SkillCatalog
{
    private const string CoreResourceName = "BbdownCli.SkillData.core.SKILL.md";
    private const string ReferencePrefix = "BbdownCli.SkillData.core.references.";

    public static IReadOnlyList<BuiltinSkill> List()
    {
        return [LoadCore()];
    }

    public static BuiltinSkill Get(string id)
    {
        var normalized = id.Trim( ).ToLowerInvariant( );
        if (normalized == "core")
        {
            return LoadCore();
        }

        throw new CliUsageException($"未知 skill：{id}（可用：{string.Join(", ", List().Select(skill => skill.Id))}）");
    }

    public static SkillReference ResolveReference(BuiltinSkill skill, string query)
    {
        var normalized = query.Trim( ).Replace('\\', '/');
        if (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized.StartsWith("references/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["references/".Length..];
        }

        if (normalized.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^3];
        }

        var reference = skill.References.FirstOrDefault(item => item.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        if (reference is not null)
        {
            return reference;
        }

        var available = skill.References.Count == 0
            ? "无"
            : string.Join(", ", skill.References.Select(item => item.Name));
        throw new CliUsageException($"未知参考文档：{query}（可用：{available}）");
    }

    private static BuiltinSkill LoadCore()
    {
        var assembly = typeof(SkillCatalog).Assembly;
        var content = ReadResource(assembly, CoreResourceName);
        var references = assembly.GetManifestResourceNames( )
            .Where(name => name.StartsWith(ReferencePrefix, StringComparison.Ordinal) && name.EndsWith(".md", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => new SkillReference(name[ReferencePrefix.Length..^3], ReadResource(assembly, name)))
            .ToArray();

        return new BuiltinSkill(
            "core",
            "bbdown-cli 核心使用指南（resolve/download/login 工作流、JSON 契约与安全规则）",
            content,
            references);
    }

    private static string ReadResource(System.Reflection.Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"缺少嵌入的 skill 资源：{name}");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd( ).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\r', '\n');
    }
}
