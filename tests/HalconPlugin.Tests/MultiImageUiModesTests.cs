using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task MultiImageUiModesWorkEndToEndAndAreDiscoverable()
    {
        await using var client = Open("multi-image-ui-modes");
        await client.Start();

        var modes = await client.Tool("halcon_list_ui_modes", new { });
        var modeIds = modes.GetProperty("modes").EnumerateArray().Select(m => Get(m, "id")).ToArray();
        Assert.Contains("single", modeIds);
        Assert.Contains("filmstrip", modeIds);
        Assert.Contains("split", modeIds);
        Assert.Contains("pairs", modeIds);
        Assert.Contains("stack", modeIds);

        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Multi-image modes" }), "id");
        string img1 = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image, preview = false }), "id");
        string img2 = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image, preview = false }), "id");

        var filmstrip = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "Annotate defects across images",
            imageIds = new[] { img1, img2 },
            operations = new[] { "rectangle" },
            uiMode = "filmstrip"
        });
        var split = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "Compare reference and target",
            imageIds = new[] { img1, img2 },
            operations = new[] { "rectangle" },
            roiPurposes = new[] { "Golden", "Search" },
            roiPurposeImageIds = new[] { img1, img2 },
            uiMode = "split",
            referenceImageId = img1
        });
        var pairs = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "Mark 2 corresponding point pairs",
            imageIds = new[] { img1, img2 },
            operations = new[] { "point" },
            uiMode = "pairs",
            minPairs = 2
        });
        var stack = await client.Tool("halcon_request_interaction", new
        {
            sessionId,
            question = "Draw shared ROI across lighting layers",
            imageIds = new[] { img1, img2 },
            operations = new[] { "rectangle" },
            uiMode = "stack",
            sharedRoi = true,
            layerLabels = new[] { "North", "East" }
        });

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 920 } });

        // 1. Filmstrip mode
        await page.GotoAsync(Get(filmstrip, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#modeBadge")).ToHaveTextAsync("Filmstrip");
        await Expect(page.Locator("#filmstripBar")).ToBeVisibleAsync();
        await Expect(page.Locator("#filmstripList .film-thumb")).ToHaveCountAsync(2);
        await page.Locator("#filmNext").ClickAsync();
        await Expect(page.Locator("#filmstripList .film-thumb").Nth(1)).ToHaveAttributeAsync("aria-selected", "true");

        // 2. Split View mode (fixed left Reference + auto-switch per roiPurposeImageIds)
        await page.GotoAsync("about:blank");
        await page.GotoAsync(Get(split, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#modeBadge")).ToHaveTextAsync("Split View");
        await Expect(page.Locator("#refPane")).ToBeVisibleAsync();
        await Expect(page.Locator("#refPixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#stageWrap")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("edit-left"));
        await Expect(page.Locator("#splitSwap")).ToHaveTextAsync("Edit Target");
        await page.Locator("#splitSwap").ClickAsync();
        await Expect(page.Locator("#splitSwap")).ToHaveTextAsync("Edit Reference");
        // Clicking Add ROI Golden must auto-focus back to Left Reference pane
        await page.GetByRole(AriaRole.Button, new() { Name = "Add ROI Golden", Exact = true }).ClickAsync();
        await Expect(page.Locator("#stageWrap")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("edit-left"));
        await Expect(page.Locator("#splitSwap")).ToHaveTextAsync("Edit Target");

        // 3. Corresponding Point Pairs mode (click Left -> Right x 2, then submit)
        await page.GotoAsync("about:blank");
        await page.GotoAsync(Get(pairs, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#refPixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#modeBadge")).ToHaveTextAsync("Point Pairs");
        await Expect(page.Locator("#complete")).ToBeDisabledAsync();
        var refBox = await page.Locator("#refScene").BoundingBoxAsync();
        var mainBox = await page.Locator("#scene").BoundingBoxAsync();
        Assert.NotNull(refBox);
        Assert.NotNull(mainBox);
        await page.Mouse.ClickAsync(refBox!.X + refBox.Width * 0.4f, refBox.Y + refBox.Height * 0.4f);
        await Expect(page.Locator("#pairsStepTitle")).ToContainTextAsync("P1'");
        await page.Mouse.ClickAsync(mainBox!.X + mainBox.Width * 0.45f, mainBox.Y + mainBox.Height * 0.45f);
        await Expect(page.Locator("#pairsList li")).ToHaveCountAsync(1);
        await page.Mouse.ClickAsync(refBox.X + refBox.Width * 0.6f, refBox.Y + refBox.Height * 0.6f);
        await Expect(page.Locator("#pairsStepTitle")).ToContainTextAsync("P2'");
        await page.Mouse.ClickAsync(mainBox.X + mainBox.Width * 0.65f, mainBox.Y + mainBox.Height * 0.65f);
        await Expect(page.Locator("#pairsList li")).ToHaveCountAsync(2);
        await Expect(page.Locator("#complete")).ToBeEnabledAsync();
        await page.Locator("#complete").ClickAsync();
        await Expect(page.Locator("#completed")).ToBeVisibleAsync();
        string pairsInteractionId = Get(pairs.GetProperty("interaction"), "id");
        var completedPairs = await client.Tool("halcon_get_interaction", new { sessionId, interactionId = pairsInteractionId });
        Assert.Equal("completed", Get(completedPairs, "state"));
        Assert.Equal(2, completedPairs.GetProperty("pairs").GetArrayLength());

        // 4. Multi-light Stack mode
        await page.GotoAsync("about:blank");
        await page.GotoAsync(Get(stack, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(page.Locator("#modeBadge")).ToHaveTextAsync("Layer Stack");
        await Expect(page.Locator("#stackBar")).ToBeVisibleAsync();
        await Expect(page.Locator("#stackLayers button")).ToHaveCountAsync(2);
        await Expect(page.Locator("#stackLayers button").First).ToHaveTextAsync("North");
        await Expect(page.Locator("#stackLayers button").Nth(1)).ToHaveTextAsync("East");
        await page.Locator("#stackLayers button").Nth(1).ClickAsync();
        await Expect(page.Locator("#stackLayers button").Nth(1)).ToHaveAttributeAsync("aria-pressed", "true");
    }
}
