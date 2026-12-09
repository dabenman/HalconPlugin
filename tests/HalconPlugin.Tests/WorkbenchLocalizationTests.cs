using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task WorkbenchDefaultsToEnglishAutoDetectsChineseAndSwitchesManually()
    {
        await using var client = Open("i18n-workbench");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Localization check" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image, preview = false }), "id");

        var english = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "Select the target clip in the image",
            imageIds = new[] { imageId },
            operations = new[] { "rectangle" }
        });
        var japanese = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "画像からクリップを選択してください",
            imageIds = new[] { imageId },
            operations = new[] { "rectangle" }
        });
        var chinese = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "請框選影像中的目標迴紋針",
            imageIds = new[] { imageId },
            operations = new[] { "rectangle" }
        });

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1200, Height = 900 } });

        // 1. English question -> English default + manual toggle to Traditional Chinese and back
        await page.GotoAsync(Get(english, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("Submit & continue");
        await Expect(page.Locator("button[data-lang=en]")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.Locator("button[data-lang='zh-Hant']").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "zh-Hant");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("送出並繼續");
        await Expect(page.Locator("button[data-lang='zh-Hant']")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.Locator("button[data-lang=en]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("Submit & continue");

        // 2. Non-Chinese (Japanese) question -> English default
        await page.GotoAsync("about:blank");
        await page.GotoAsync(Get(japanese, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("Submit & continue");

        // 3. Chinese question -> Traditional Chinese automatically, manual switch to EN works
        await page.GotoAsync("about:blank");
        await page.GotoAsync(Get(chinese, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "zh-Hant");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("送出並繼續");
        await page.Locator("button[data-lang=en]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Expect(page.Locator("#complete")).ToHaveTextAsync("Submit & continue");
    }
}
