namespace BbdownCli;

/// <summary>
/// skills 子命令：列出/输出内置 Agent 使用指南。只写 stdout 纯文本，不触发网络、Cookie 或文件写入；
/// 参数错误走统一 CliException/CliUsageException 映射（退出码 2）。
/// </summary>
internal static class SkillsCommand
{
    public static int Run(ParsedArgs parsed, TextWriter stdout)
    {
        if (parsed.Positionals.Count == 0)
        {
            throw new CliUsageException("缺少 skills 子命令（可选 list / get；使用 skills --help 查看用法）");
        }

        var action = parsed.Positionals[0].Trim( ).ToLowerInvariant( );
        var rest = parsed.Positionals.Skip(1).ToList( );
        return action switch
        {
            "list" => RunList(parsed, rest, stdout),
            "get" => RunGet(parsed, rest, stdout),
            _ => throw new CliUsageException($"未知 skills 子命令：{parsed.Positionals[0]}（可选 list / get）"),
        };
    }

    private static int RunList(ParsedArgs parsed, List<string> rest, TextWriter stdout)
    {
        EnsureNoExtraPositionals(rest);
        if (parsed.HasFlag("full") || parsed.GetList("ref").Count > 0)
        {
            throw new CliUsageException("skills list 不接受 --ref 或 --full");
        }

        foreach (var skill in SkillCatalog.List( ))
        {
            stdout.WriteLine($"{skill.Id}\t{skill.Summary}");
        }

        stdout.Flush( );
        return 0;
    }

    private static int RunGet(ParsedArgs parsed, List<string> rest, TextWriter stdout)
    {
        if (rest.Count == 0)
        {
            throw new CliUsageException("缺少 skill 名称（如 skills get core）");
        }

        if (rest.Count > 1)
        {
            throw new CliUsageException($"多余的位置参数：{string.Join(' ', rest.Skip(1))}");
        }

        var full = parsed.HasFlag("full");
        var refs = parsed.GetList("ref");
        if (full && refs.Count > 0)
        {
            throw new CliUsageException("--full 不能与 --ref 同时指定");
        }

        var skill = SkillCatalog.Get(rest[0]);
        if (refs.Count > 0)
        {
            var references = refs.Select(query => SkillCatalog.ResolveReference(skill, query)).ToList( );
            WriteBlocks(stdout, references.Select(reference => reference.Content));
            return 0;
        }

        if (full)
        {
            stdout.WriteLine(skill.Content);
            foreach (var reference in skill.References)
            {
                stdout.WriteLine( );
                stdout.WriteLine("---");
                stdout.WriteLine( );
                stdout.WriteLine($"<!-- reference: references/{reference.Name}.md -->");
                stdout.WriteLine( );
                stdout.WriteLine(reference.Content);
            }

            stdout.Flush( );
            return 0;
        }

        stdout.WriteLine(skill.Content);
        stdout.Flush( );
        return 0;
    }

    private static void WriteBlocks(TextWriter stdout, IEnumerable<string> blocks)
    {
        var first = true;
        foreach (var block in blocks)
        {
            if (!first)
            {
                stdout.WriteLine( );
                stdout.WriteLine("---");
                stdout.WriteLine( );
            }

            stdout.WriteLine(block);
            first = false;
        }

        stdout.Flush( );
    }

    private static void EnsureNoExtraPositionals(List<string> rest)
    {
        if (rest.Count > 0)
        {
            throw new CliUsageException($"多余的位置参数：{string.Join(' ', rest)}");
        }
    }
}
