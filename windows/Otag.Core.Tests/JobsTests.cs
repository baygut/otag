using Otag.Claude;

namespace Otag.Tests;

public class JobsTests
{
    [Fact]
    public void AWorkerIsKeptReadyAndRenewed()
    {
        var main = new ManualMain();
        List<FakeWorker> made = [];
        var jobs = new Jobs(main, () => { made.Add(new FakeWorker()); return made[^1]; });
        jobs.Prepare();
        jobs.Prepare();
        Assert.Single(made);
        var job = jobs.Begin("A", "a");
        main.Pass(0.1);
        Assert.Equal(Job.States.Working, job.State);
        Assert.Equal(2, made.Count);
        made[1].Born = DateTime.UtcNow.AddMinutes(-20);
        main.Pass(700);
        Assert.True(made[1].IsStopped);
        Assert.Equal(3, made.Count);
        jobs.Stop(job);
        Assert.True(made[0].IsStopped);
        jobs.ShutDown();
        Assert.True(made[^1].IsStopped);
    }

    [Fact]
    public void AJobThatLosesItsProcessFails()
    {
        var main = new ManualMain();
        var worker = new FakeWorker();
        var jobs = new Jobs(main, () => worker);
        var job = jobs.Begin("A", "a");
        main.Pass(0.1);
        worker.OnNews(new WorkerNews.Step("Webde arıyor"));
        worker.OnNews(new WorkerNews.Step("Webde arıyor"));
        worker.OnNews(new WorkerNews.Gone());
        Assert.Equal(Job.States.Failed, job.State);
        Assert.Single(job.Trail);
        Assert.Equal(Job.States.Failed, new Jobs(main, () => throw new FileNotFoundException()).Begin("B", "b").State);
    }

    [Fact]
    public void ApprovalsShowEverythingThatWouldBeSent()
    {
        Texts.Language = "tr";
        var plan = new ApprovalPlan(FakeWorker.Asks("send message", ("attachments", "[]"), ("body", "Merhaba"), ("priority", "high"), ("subject", "Özet"), ("to", "[\"a@example.com\",\"b@example.com\"]")));
        Assert.Equal(("Mesaj gönderilsin mi?", "Gönder", "Gönderme", "Merhaba"), (plan.Question, plan.Yes, plan.No, plan.Message));
        Assert.Equal([("Kime", "a@example.com, b@example.com"), ("Konu", "Özet"), ("Priority", "high")], plan.Rows);
        Assert.True(new ApprovalPlan(FakeWorker.Asks("delete file")).IsRisky);
        Assert.Equal("Devam edeyim mi?", new ApprovalPlan(FakeWorker.Asks("rename thing")).Question);
        // What the buttons say must be understood when it is spoken.
        foreach (var action in (string[])["send message", "delete file", "share file", "merge request", "rename thing", "pay bill"])
            foreach (var language in (string[])["tr", "en"])
            {
                Texts.Language = language;
                var p = new ApprovalPlan(FakeWorker.Asks(action));
                Assert.True(Verdict.Of(p.SayYes), p.SayYes);
                Assert.Equal(false, Verdict.Of(p.SayNo));
            }
        Texts.Language = "en";
    }

    [Theory]
    [InlineData("mcp__claude_ai_Gmail__list_messages", true)]
    [InlineData("mcp__drive__list_shared_drives", true)]
    [InlineData("mcp__x__get_link", false)]
    [InlineData("mcp__x__send_message", false)]
    [InlineData("mcp__x__getThenSend", false)]
    [InlineData("mcp__x__search_and_delete", false)]
    [InlineData("mcp__x__frobnicate", false)]
    [InlineData("WebSearch", true)]
    [InlineData("Bash", false)]
    [InlineData("PowerShell", false)]
    public void OnlyNamesThatPlainlyReadAreLetThrough(string tool, bool reads) => Assert.Equal(reads, ToolNames.OnlyReads(tool));

    [Theory]
    [InlineData("mcp__gmail__send_message"), InlineData("mcp__gmail__gmail_send"), InlineData("mcp__x__sendMail"), InlineData("mcp__x__batchDelete"), InlineData("mcp__pay_co__refund_order")]
    [InlineData("mcp__x__files_share_public"), InlineData("mcp__slack__post_message"), InlineData("mcp__git__merge_pull_request"), InlineData("mcp__cal__invite")]
    public void WhateverSendsDeletesOrPaysAsksFirst(string tool)
    {
        var rules = System.Text.Json.JsonDocument.Parse(ClaudeWorker.Settings).RootElement.GetProperty("permissions").GetProperty("ask").EnumerateArray().Select(r => r.GetString()!);
        Assert.Contains(rules, r => System.Text.RegularExpressions.Regex.IsMatch(tool, "^" + System.Text.RegularExpressions.Regex.Escape(r).Replace("\\*", ".*") + "$"));
        Assert.False(ToolNames.OnlyReads(tool));
    }

    [Fact]
    public void ServicesAreReadFromTheList()
    {
        var found = ClaudeCode.ReadServices("Checking MCP server health...\n\nclaude.ai Gmail: https://gmail.example.com/mcp - \u2714 Connected\nplugin:a:b: x - \u2714 Connected\nteams: node server.js - \u2718 Failed to connect\n");
        Assert.Equal([new("Gmail", true), new("teams", false)], found);
    }

    [Fact]
    public void SkillsAreLinkedAndListed()
    {
        var (folder, source) = (Here.Folder(), Path.Combine(Here.Folder(), "skills"));
        Directory.CreateDirectory(Path.Combine(source, "rapor"));
        File.WriteAllText(Path.Combine(source, "rapor", "SKILL.md"), "---\nname: rapor\ndescription: \"Haftalık rapor yazar\"\n---\n");
        var skills = new ClaudeSkills(folder, source);
        Assert.Equal(new Skill("rapor", "Haftalık rapor yazar"), Assert.Single(skills.All()));
        var plugin = skills.Plugin()!;
        Assert.True(File.Exists(Path.Combine(plugin, "skills", "rapor", "SKILL.md")));
        Assert.Equal(plugin, skills.Plugin());
        Assert.True(skills.Contains(Path.Combine(source, "rapor", "SKILL.md")));
        Assert.False(skills.Contains(Path.Combine(source, "..", "secret.txt")));
        Assert.Null(new ClaudeSkills(folder, Path.Combine(folder, "nothing")).Plugin());
    }

    [Fact]
    public void PromptsAreCompleteAndSpeakOfWindows()
    {
        var brain = Prompts.Read("brain.txt");
        foreach (var verb in Agent.Verbs) Assert.Contains(verb, brain);
        foreach (var text in (string[])[brain, Prompts.JobAlone("claude"), Prompts.JobAlone("chatgpt")])
            foreach (var word in (string[])["cmd+", "macOS", "Accessibility", "\u2014", "{TOOLS}"]) Assert.DoesNotContain(word, text);
        foreach (var assistant in (string[])["claude", "chatgpt"]) Assert.Contains("QUESTION:", Prompts.JobAlone(assistant));
    }
}
