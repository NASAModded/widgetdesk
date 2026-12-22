using WidgetDesk.Services;

var failures = 0;

void Check(string name, string actual, string expected)
{
    var ok = actual == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}: {actual} (expected {expected})");
}

// Auto-detection from key prefixes.
Check("anthropic key", AiService.ResolveProvider("auto", "sk-ant-api03-xyz"), "anthropic");
Check("gemini key", AiService.ResolveProvider("auto", "AIzaSyD-xyz"), "gemini");
Check("openai key", AiService.ResolveProvider("auto", "sk-proj-xyz"), "openai");
Check("openrouter key", AiService.ResolveProvider("auto", "sk-or-v1-xyz"), "openrouter");
Check("opencode key", AiService.ResolveProvider("auto", "oc_sk_fb123"), "opencode-go");
Check("no key -> free", AiService.ResolveProvider("auto", ""), "free");
Check("opencode go model", AiService.DefaultModel("opencode-go"), "deepseek-v4.1-flash");
Check("free model", AiService.DefaultModel("free"), "openai-fast");

// Explicit provider wins over the prefix.
Check("explicit custom", AiService.ResolveProvider("custom", "sk-ant-xyz"), "custom");
Check("explicit gemini", AiService.ResolveProvider("gemini", "sk-xyz"), "gemini");

// Model defaults only fill in a mismatch for Claude/Gemini, never custom models.
Check("anthropic model default", AiService.ResolveModel("anthropic", "gpt-4o"), "claude-3-5-haiku-latest");
Check("anthropic model kept", AiService.ResolveModel("anthropic", "claude-3-5-sonnet-latest"), "claude-3-5-sonnet-latest");
Check("gemini model default", AiService.ResolveModel("gemini", ""), "gemini-2.0-flash");
Check("custom model kept", AiService.ResolveModel("openai", "llama-3.3-70b"), "llama-3.3-70b");

Console.WriteLine(failures == 0 ? "\nAll AI provider checks passed." : $"\n{failures} check(s) failed.");
return failures == 0 ? 0 : 1;
