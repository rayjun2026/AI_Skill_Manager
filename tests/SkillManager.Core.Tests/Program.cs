using SkillManager.Core.Config;
using SkillManager.Core.Models;
using SkillManager.Core.Services;

int passed = 0;
int failed = 0;

void RunTest(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

// Test 1: Frontmatter & Rule Section Parsing
RunTest("SkillMarkdownParser parses frontmatter, rules, and tokens", () =>
{
    var md = """
---
name: sample-skill
description: "한국어와 English 혼합 테스트 스킬"
author: rayjun
version: 1.2.0
tags: [wpf, dotnet, ui]
---

# Sample Skill

## First Rule
Always write clean code.

## Second Rule
Never delete original files.
""";

    var parsed = SkillMarkdownParser.Parse(md, "fallback");
    Assert(parsed.Name == "sample-skill", $"Expected name sample-skill, got {parsed.Name}");
    Assert(parsed.Author == "rayjun", $"Expected author rayjun, got {parsed.Author}");
    Assert(parsed.Tags.Count == 3, $"Expected 3 tags, got {parsed.Tags.Count}");
    Assert(parsed.Rules.Count == 2, $"Expected 2 rules, got {parsed.Rules.Count}");
    Assert(parsed.TotalTokens > 20, $"Expected >20 tokens, got {parsed.TotalTokens}");
    Assert(parsed.ActiveTokens == parsed.TotalTokens, "All rules should initially be active");
});

// Test 2: Granular Rule Toggle OFF -> ON round-trip
RunTest("SkillMarkdownParser toggles individual rule sections safely", () =>
{
    var md = """
---
name: toggle-test
description: Rule toggle test
---

## Rule A
Keep this enabled.

## Rule B
Turn this off temporarily.
""";

    var parsed1 = SkillMarkdownParser.Parse(md, "toggle-test");
    var ruleB = parsed1.Rules.Single(r => r.Heading == "Rule B");

    var disabledMd = SkillMarkdownParser.ToggleRuleSection(md, ruleB.Id, enable: false);
    Assert(disabledMd.Contains(SkillMarkdownParser.DisabledStartMarker), "Disabled marker missing");
    Assert(disabledMd.Contains(SkillMarkdownParser.DisabledEndMarker), "Disabled end marker missing");

    var parsed2 = SkillMarkdownParser.Parse(disabledMd, "toggle-test");
    Assert(parsed2.Rules.Single(r => r.Heading == "Rule A").IsEnabled, "Rule A should remain enabled");
    Assert(!parsed2.Rules.Single(r => r.Heading == "Rule B").IsEnabled, "Rule B should be disabled");
    Assert(parsed2.ActiveTokens < parsed2.TotalTokens, "Active tokens should decrease when rule is disabled");

    var reenabledMd = SkillMarkdownParser.ToggleRuleSection(disabledMd, ruleB.Id, enable: true);
    var parsed3 = SkillMarkdownParser.Parse(reenabledMd, "toggle-test");
    Assert(parsed3.Rules.All(r => r.IsEnabled), "All rules should be re-enabled");
    Assert(!reenabledMd.Contains(SkillMarkdownParser.DisabledStartMarker), "Disabled marker should be removed");
});

// Test 3: End-to-End Scan, Link, Vault Preservation, Backup & Restore
RunTest("SkillScanner + SkillLinkService preserve originals across enable/disable/restore", () =>
{
    var tempRoot = Path.Combine(Path.GetTempPath(), $"ai-skill-mgr-test-{Guid.NewGuid():N}");
    var fakeHome = Path.Combine(tempRoot, "home");
    var fakeProject = Path.Combine(tempRoot, "project");
    Directory.CreateDirectory(fakeHome);
    Directory.CreateDirectory(fakeProject);

    try
    {
        // Seed a global skill in ~/.claude/skills/my-skill
        var claudeSkillDir = Path.Combine(fakeHome, ".claude", "skills", "my-skill");
        Directory.CreateDirectory(claudeSkillDir);
        var originalContent = "---\nname: my-skill\ndescription: Safe test\n---\n\n## Rule One\nDo good.\n";
        File.WriteAllText(Path.Combine(claudeSkillDir, "SKILL.md"), originalContent);
        File.WriteAllText(Path.Combine(claudeSkillDir, "extra.md"), "extra ref");

        var linker = new SkillLinkService(fakeHome);
        var scanner = new SkillScanner(linker, fakeHome);

        // 1. Scan finds it under Claude
        var skills = scanner.ScanAll([fakeProject]);
        Assert(skills.Count == 1, $"Expected 1 skill, found {skills.Count}");
        var skill = skills[0];
        Assert(skill.AgentLinks["claude"].IsEnabled, "Claude should be enabled");
        Assert(!skill.AgentLinks["cursor"].IsEnabled, "Cursor should be disabled");

        // 2. Enable for Cursor (Junction/Symlink/Sync)
        var cursorAgent = AgentRegistry.Agents.Single(a => a.Id == "cursor");
        var status = linker.EnableSkillForAgent(skill, cursorAgent);
        Assert(status != LinkStatus.Disconnected, "Cursor link should succeed");

        var rescanned = scanner.ScanAll([fakeProject]);
        Assert(rescanned.Count == 1, $"Linked skill must deduplicate to 1, got {rescanned.Count}");
        Assert(rescanned[0].AgentLinks["claude"].IsEnabled && rescanned[0].AgentLinks["cursor"].IsEnabled,
            "Both Claude and Cursor should show as active");

        // 3. Disable DirectFolder on Claude -> must archive to Vault without losing original!
        var claudeAgent = AgentRegistry.Agents.Single(a => a.Id == "claude");
        var vaultPath = linker.DisableSkillForAgent(rescanned[0], claudeAgent);
        Assert(Directory.Exists(vaultPath), "Original must be preserved in Vault");
        Assert(File.Exists(Path.Combine(vaultPath, "SKILL.md")), "SKILL.md must exist in Vault");
        Assert(!Directory.Exists(claudeSkillDir), "Claude folder entry should be removed");

        // 4. Edit & Restore Original Backup
        var modified = originalContent + "\n## Added Rule\nTemporary.\n";
        linker.SaveSkillMarkdown(rescanned[0], modified);
        Assert(linker.HasOriginalBackup(rescanned[0].CanonicalPath), "Original backup must exist");
        Assert(File.ReadAllText(rescanned[0].SkillFilePath).Contains("Added Rule"), "Modified content should be saved");

        var restored = linker.RestoreOriginalMarkdown(rescanned[0]);
        Assert(restored, "RestoreOriginalMarkdown should return true");
        Assert(File.ReadAllText(rescanned[0].SkillFilePath) == originalContent, "Restored content must match original exactly");
    }
    finally
    {
        try { Directory.Delete(tempRoot, recursive: true); } catch { }
    }
});

// Test 4: Real workspace .gemini/skills scan smoke test
RunTest("SkillScanner scans real workspace .gemini/skills if present", () =>
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    string? repoRoot = null;
    for (int i = 0; i < 6 && dir != null; i++)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, ".gemini", "skills")))
        {
            repoRoot = dir.FullName;
            break;
        }
        dir = dir.Parent;
    }

    if (repoRoot != null)
    {
        var fakeHome = Path.Combine(Path.GetTempPath(), $"ai-skill-mgr-empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(fakeHome);
        try
        {
            var scanner = new SkillScanner(new SkillLinkService(fakeHome), fakeHome);
            var localSkills = scanner.ScanAll([repoRoot]);
            Assert(localSkills.Any(s => s.Name.Equals("ui-ux-pro-max", StringComparison.OrdinalIgnoreCase)),
                "Should discover ui-ux-pro-max in workspace .gemini/skills");

            var designSkill = localSkills.FirstOrDefault(s => s.Name.Equals("design", StringComparison.OrdinalIgnoreCase));
            var uiuxSkill = localSkills.FirstOrDefault(s => s.Name.Equals("ui-ux-pro-max", StringComparison.OrdinalIgnoreCase));
            Assert(designSkill != null && designSkill.OutgoingRelations.Any(r => r.TargetSkillName == "ui-ux-pro-max"),
                "design should detect outgoing relation to ui-ux-pro-max");
            Assert(designSkill!.MissingDependencyCount > 0,
                "design should detect missing external dependencies like chrome-devtools/frontend-design");
            Assert(uiuxSkill != null && uiuxSkill.IncomingRelations.Any(r => r.SourceSkillName == "design"),
                "ui-ux-pro-max should detect incoming reference from design");

            Console.WriteLine($"       -> Discovered {localSkills.Count} local skills, design outgoing={designSkill.OutgoingRelations.Count} (missing={designSkill.MissingDependencyCount}), ui-ux-pro-max incoming={uiuxSkill!.IncomingRelations.Count}");
        }
        finally
        {
            try { Directory.Delete(fakeHome, recursive: true); } catch { }
        }
    }
});

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
