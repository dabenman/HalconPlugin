using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task GuidedEditorUsesProposedRoisOnTheirOriginalImages()
    {
        await using var client = Open("guided-draft-rois");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "海綿正常紋理" }), "id");
        var names = new[] { "01 正常紋理", "02 正常紋理" };
        var images = new string[names.Length];
        var drafts = new string[names.Length];
        for (int index = 0; index < names.Length; index++)
        {
            images[index] = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
            drafts[index] = Get(await client.Tool("halcon_propose_roi", new { sessionId, draft = new
            {
                imageId = images[index], name = names[index],
                geometry = new Geometry(130, 165, 65, 50, Shape: "rectangle")
            } }), "id");
        }
        var opened = await client.Tool("halcon_request_interaction", new
        {
            sessionId, question = "請確認 01、02 各一個正常紋理區域", imageIds = images,
            operations = new[] { "rectangle" }, roiPurposes = names
        });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1200, Height = 960 } });
        await page.GotoAsync(Get(opened, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        var finish = page.Locator("#finishRoi");
        var complete = page.Locator("#complete");
        ILocator Review(string name) => page.GetByRole(AriaRole.Button, new() { Name = "確認 ROI " + name });
        await Expect(complete).ToBeDisabledAsync();
        await Expect(Review(names[1])).ToBeDisabledAsync();
        await Review(names[0]).ClickAsync();
        await Expect(page.Locator("#imageList")).ToHaveValueAsync(images[0]);
        await Expect(page.Locator("#draft .selection-shape")).ToBeVisibleAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "guided-roi-draft.png") });
        await Drag(page, await Screen(page, 130, 165), await Screen(page, 155, 190));
        await finish.ClickAsync();
        await Review(names[1]).ClickAsync();
        await Expect(page.Locator("#imageList")).ToHaveValueAsync(images[1]);
        await Expect(page.Locator("#draft .selection-shape")).ToBeVisibleAsync();
        await finish.ClickAsync();
        await Expect(complete).ToBeEnabledAsync();
        await complete.ClickAsync();
        await Expect(page.Locator("#completed")).ToBeVisibleAsync();

        var result = await client.Tool("halcon_get_interaction", new
        {
            sessionId, interactionId = Get(opened.GetProperty("interaction"), "id")
        });
        var snapshots = result.GetProperty("selection_snapshots");
        for (int index = 0; index < drafts.Length; index++)
        {
            Assert.Equal(drafts[index], Get(snapshots[index], "id"));
            Assert.Equal(images[index], Get(snapshots[index], "image_id"));
            Assert.True(snapshots[index].GetProperty("confirmed").GetBoolean());
        }
        Assert.Equal(2, snapshots[0].GetProperty("revision").GetInt32());
        Assert.Equal(1, snapshots[1].GetProperty("revision").GetInt32());
        Assert.Equal(2, (await client.Tool("halcon_get_session", new { sessionId })).GetProperty("rois").GetArrayLength());
    }

    [Fact]
    public async Task DrawingIsOneShotAndPurposeSlotsSurviveEditingAndDeletion()
    {
        await using var client = Open("roi-purposes");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "ROI 用途" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var opened = await client.Call("halcon_request_interaction", new
        {
            sessionId, question = "各框一個 Golden 和搜尋區", imageIds = new[] { imageId },
            operations = new[] { "rectangle" }, roiPurposes = new[] { "Golden", "搜尋區" }
        });
        var result = opened.GetProperty("structuredContent");
        string id = Get(result.GetProperty("interaction"), "id");
        string viewToken = Get(opened.GetProperty("_meta"), "view_token");
        Assert.Equal("roi_count_mismatch", await client.Error("halcon_ui_action", new
        {
            viewToken, action = "complete",
            payload = new { id, revision = 1, submission_id = "incomplete", state = "completed",
                selections = Array.Empty<RoiRevisionRef>(), image_ids = Array.Empty<string>() }
        }));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1200, Height = 960 } });
        await page.GotoAsync(Get(result, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        var rectangle = page.Locator("button[data-mode=rectangle]");
        var pan = page.Locator("button[data-mode=pan]");
        var complete = page.Locator("#complete");
        var rows = page.Locator("#guidedList li");
        var progress = page.Locator("#guidedProgress");
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        var addGolden = Button("新增 ROI Golden");
        var addSearch = Button("新增 ROI 搜尋區");
        var finish = Button("完成 ROI");
        await Expect(complete).ToBeDisabledAsync();
        await Expect(rectangle).ToBeDisabledAsync();
        await Expect(rows).ToHaveCountAsync(2);
        await Expect(addSearch).ToBeDisabledAsync();
        await addGolden.ClickAsync();
        await Expect(page.Locator("#activeRoi")).ToHaveTextAsync("正在新增 Golden");
        var blank = await Screen(page, 150, 350);
        await page.Mouse.ClickAsync(blank[0], blank[1]);
        await Expect(finish).ToBeDisabledAsync();
        await Drag(page, await Screen(page, 80, 100), await Screen(page, 180, 230));
        await Expect(pan).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator("#activeRoi")).ToHaveTextAsync("正在編輯 Golden");
        await page.Mouse.ClickAsync(blank[0], blank[1]);
        await Expect(addSearch).ToBeDisabledAsync();
        await Expect(progress).ToContainTextAsync("0／2");
        await Drag(page, await Screen(page, 130, 165), await Screen(page, 155, 190));
        Assert.InRange(double.Parse(await page.Locator("#row").InputValueAsync(), System.Globalization.CultureInfo.InvariantCulture), 154, 156);
        await finish.ClickAsync();
        await Expect(progress).ToContainTextAsync("1／2");
        var goldenBefore = (await client.Tool("halcon_get_session", new { sessionId })).GetProperty("rois")[0];
        await addSearch.ClickAsync();
        await Expect(Button("編輯 Golden")).ToBeDisabledAsync();
        await Drag(page, await Screen(page, 240, 280), await Screen(page, 355, 455));
        await finish.ClickAsync();
        await Expect(progress).ToContainTextAsync("2／2");
        await Expect(rectangle).ToBeDisabledAsync();
        await Expect(complete).ToBeEnabledAsync();
        var existing = (await client.Tool("halcon_get_session", new { sessionId })).GetProperty("rois");
        var duplicate = new RoiRevisionRef(Get(existing[0], "id"), existing[0].GetProperty("revision").GetInt32());
        Assert.Equal("roi_count_mismatch", await client.Error("halcon_ui_action", new
        {
            viewToken, action = "complete",
            payload = new { id, revision = 1, submission_id = "duplicate", state = "completed",
                selections = new[] { duplicate, duplicate }, image_ids = Array.Empty<string>() }
        }));
        await Button("編輯 Golden").ClickAsync();
        await Expect(complete).ToBeDisabledAsync();
        await Expect(Button("編輯 搜尋區")).ToBeDisabledAsync();
        await Drag(page, await Screen(page, 155, 190), await Screen(page, 170, 210));
        await finish.ClickAsync();
        await Expect(complete).ToBeEnabledAsync();
        await Button("刪除 搜尋區").ClickAsync();
        await Expect(rows).ToHaveCountAsync(2);
        await Expect(complete).ToBeDisabledAsync();
        await addSearch.ClickAsync();
        await Drag(page, await Screen(page, 240, 280), await Screen(page, 355, 455));
        await finish.ClickAsync();
        await Expect(complete).ToBeEnabledAsync();
        await page.Locator("#addExtraRoi").ClickAsync();
        await page.Locator("#roiName").FillAsync("補充觀察");
        await Drag(page, await Screen(page, 90, 110), await Screen(page, 195, 240));
        await finish.ClickAsync();
        await Expect(progress).ToContainTextAsync("2／2");
        await Expect(page.Locator("#extraRois")).ToContainTextAsync("補充觀察");
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "roi-purpose-editor.png"), FullPage = true });
        await page.SetViewportSizeAsync(375, 1000);
        await page.Locator("#fit").ClickAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "roi-purpose-editor-narrow.png"), FullPage = true });
        await complete.ClickAsync();
        await Expect(page.Locator("#completed")).ToBeVisibleAsync();
        var completed = await client.Tool("halcon_get_interaction", new { sessionId, interactionId = id });
        var assignments = completed.GetProperty("roi_assignments");
        Assert.Equal("Golden", Get(assignments[0], "purpose"));
        Assert.Equal("搜尋區", Get(assignments[1], "purpose"));
        var snapshots = completed.GetProperty("selection_snapshots");
        Assert.Equal("Golden", Get(snapshots[0], "name"));
        Assert.Equal(Get(goldenBefore, "id"), Get(assignments[0].GetProperty("selection"), "id"));
        Assert.True(snapshots[0].GetProperty("revision").GetInt32() > goldenBefore.GetProperty("revision").GetInt32());
        Assert.Equal("補充觀察", Get(snapshots[2], "name"));
        Assert.Equal(Get(completed.GetProperty("supplemental_selections")[0], "id"), Get(snapshots[2], "id"));
    }
}
