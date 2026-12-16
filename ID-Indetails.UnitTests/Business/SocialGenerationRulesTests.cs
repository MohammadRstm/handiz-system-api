using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class SocialGenerationRulesTests
{
    private const string Picture = "https://hourline.test/picture.jpg";
    private const string Second = "https://hourline.test/second.jpg";

    [Theory]
    [InlineData(SocialGenerationKind.Animate, "orbit")]
    [InlineData(SocialGenerationKind.Transition, "smooth")]
    [InlineData(SocialGenerationKind.Relight, "golden_hour")]
    public void Every_prompt_of_the_building_keeps_it_exactly_and_asks_for_no_people_or_text(SocialGenerationKind kind, string preset)
    {
        var prompt = SocialGenerationRules.Prompt(kind, preset, null);

        prompt.ShouldContain(SocialGenerationRules.IsVideo(kind) ? SocialGenerationRules.KeepInMotion : SocialGenerationRules.KeepTheBuilding);
        prompt.ShouldContain("No people, no text, no logos.");
        prompt.ShouldNotContain("Also:");
    }

    [Theory]
    [InlineData(SocialGenerationKind.Animate)]
    [InlineData(SocialGenerationKind.Transition)]
    public void A_video_s_prompt_is_short_says_what_is_wanted_and_keeps_the_camera_steady(SocialGenerationKind kind)
    {
        foreach (var preset in SocialGenerationRules.PresetsOf(kind))
        {
            var prompt = SocialGenerationRules.Prompt(kind, preset, null);

            // Kling's guide: describe the result wanted, since "do not" sentences raise errors
            prompt.ShouldNotContain("Do not", customMessage: preset);
            prompt.ShouldNotContain(SocialGenerationRules.KeepTheBuilding, customMessage: preset);
            prompt.ShouldContain("Steady camera, level horizon, straight vertical lines.", customMessage: preset);
            prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBeLessThanOrEqualTo(65, customMessage: preset);
        }
    }

    [Fact]
    public void A_still_camera_is_never_also_told_that_only_the_camera_moves()
    {
        var prompt = SocialGenerationRules.Prompt(SocialGenerationKind.Animate, "gentle_life", null);

        prompt.ShouldContain("A locked, static camera");
        prompt.ShouldContain("The architecture does not move.");
        prompt.ShouldNotContain("Only the camera moves.");
        SocialGenerationRules.Prompt(SocialGenerationKind.Animate, "push_in", null).ShouldContain("Only the camera moves.");
    }

    [Theory]
    [InlineData("day_to_night", "Only the light changes.")]
    [InlineData("empty_to_furnished", "Only the furnishing changes.")]
    public void A_transition_that_changes_the_scene_locks_the_camera_and_lets_only_that_change(string preset, string only)
    {
        var prompt = SocialGenerationRules.Prompt(SocialGenerationKind.Transition, preset, null);

        prompt.ShouldContain("locked camera at the same viewpoint");
        prompt.ShouldContain(only);
        prompt.ShouldNotContain("Only the camera moves.");
        prompt.ShouldContain(SocialGenerationRules.KeepInMotion);
    }

    [Fact]
    public void An_edit_keeps_the_framing_and_every_part_not_asked_to_change()
    {
        var relit = SocialGenerationRules.Prompt(SocialGenerationKind.Relight, "dusk", null);
        relit.ShouldContain("Keep the camera angle, framing, crop and landscaping");
        relit.ShouldContain("Change only the light, the sky and the weather.");

        var staged = SocialGenerationRules.Prompt(SocialGenerationKind.Stage, "classic", null);
        staged.ShouldContain("Treat the picture as the source of truth");
        staged.ShouldContain("Do not repaint, change the flooring");
        staged.ShouldContain("each sized to the room, with contact shadows under it");
    }

    [Fact]
    public void A_staged_room_keeps_the_room_and_adds_only_furniture()
    {
        var prompt = SocialGenerationRules.Prompt(SocialGenerationKind.Stage, "warm_minimal", null);

        prompt.ShouldContain(SocialGenerationRules.KeepTheRoom);
        prompt.ShouldContain("Add only furniture");
        prompt.ShouldNotContain(SocialGenerationRules.KeepTheBuilding);
    }

    [Fact]
    public void A_person_s_note_comes_after_the_line_that_keeps_the_building()
    {
        var prompt = SocialGenerationRules.Prompt(SocialGenerationKind.Relight, "dusk", "  Lights on in the pool.  ");

        prompt.ShouldEndWith("Also: Lights on in the pool.");
        prompt.IndexOf(SocialGenerationRules.KeepTheBuilding, StringComparison.Ordinal)
            .ShouldBeLessThan(prompt.IndexOf("Also:", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_recipe_offers_its_own_presets_and_only_a_transition_takes_two_pictures()
    {
        SocialGenerationRules.PresetsOf(SocialGenerationKind.Animate).ShouldBe(["push_in", "orbit", "pan", "rise", "gentle_life"]);
        SocialGenerationRules.PresetsOf(SocialGenerationKind.Transition).ShouldBe(["smooth", "day_to_night", "empty_to_furnished"]);
        SocialGenerationRules.PresetsOf(SocialGenerationKind.Relight).ShouldBe(["golden_hour", "dusk", "night", "overcast", "rain"]);
        SocialGenerationRules.IsPreset(SocialGenerationKind.Relight, "orbit").ShouldBeFalse();
        Enum.GetValues<SocialGenerationKind>().Where(SocialGenerationRules.TakesTwoPictures).ShouldBe([SocialGenerationKind.Transition]);
        Enum.GetValues<SocialGenerationKind>().Where(SocialGenerationRules.IsVideo)
            .ShouldBe([SocialGenerationKind.Animate, SocialGenerationKind.Transition]);
    }

    [Fact]
    public void A_choice_is_checked_against_its_recipe()
    {
        static string? Field(RuleDenial? denial) => denial?.Field;

        SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, "orbit", 5, false).ShouldBeNull();
        SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, "orbit", 10, false).ShouldBeNull();
        SocialGenerationRules.CheckChoice(SocialGenerationKind.Transition, "smooth", 5, true).ShouldBeNull();
        SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, "rain", null, false).ShouldBeNull();

        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, "dusk", 5, false)).ShouldBe("preset");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, "orbit", null, false)).ShouldBe("durationSeconds");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, "orbit", 7, false)).ShouldBe("durationSeconds");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Stage, "classic", 5, false)).ShouldBe("durationSeconds");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Transition, "smooth", 5, false)).ShouldBe("secondAssetId");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, "dusk", null, true)).ShouldBe("secondAssetId");
    }

    [Fact]
    public void A_prompt_of_one_s_own_takes_the_place_of_the_preset_and_of_the_note()
    {
        static string? Field(RuleDenial? denial) => denial?.Field;
        const string own = SocialGenerationRules.OwnPrompt;

        SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, own, null, false, "Moonlight on the pool.").ShouldBeNull();
        SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, own, 10, false, "A slow rise to the roof.").ShouldBeNull();
        SocialGenerationRules.CheckChoice(SocialGenerationKind.Transition, own, 5, true, "From the render to the photo.").ShouldBeNull();

        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, own, null, false)).ShouldBe("prompt");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, own, null, false, "   ")).ShouldBe("prompt");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, "dusk", null, false, "Moonlight.")).ShouldBe("prompt");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Relight, own, null, false, "Moonlight.", "And stars.")).ShouldBe("note");
        // the rest of the recipe still holds
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Animate, own, null, false, "A slow rise.")).ShouldBe("durationSeconds");
        Field(SocialGenerationRules.CheckChoice(SocialGenerationKind.Transition, own, 5, false, "Render to photo.")).ShouldBe("secondAssetId");
    }

    [Theory]
    [InlineData(SocialGenerationKind.Animate)]
    [InlineData(SocialGenerationKind.Transition)]
    public void A_video_from_one_s_own_prompt_still_keeps_the_building_and_the_camera_steady(SocialGenerationKind kind)
    {
        var prompt = SocialGenerationRules.Prompt(kind, SocialGenerationRules.OwnPrompt, null, "  A slow drone rise over the garden wall.  ");

        prompt.ShouldStartWith("A slow drone rise over the garden wall. ");
        prompt.ShouldContain(SocialGenerationRules.KeepInMotion);
        prompt.ShouldEndWith("Steady camera, level horizon, straight vertical lines. No people, no text, no logos.");
        // nothing of a preset is mixed in
        prompt.ShouldNotContain("Only the camera moves.");
    }

    [Fact]
    public void An_edit_from_one_s_own_prompt_still_keeps_the_building_or_the_room()
    {
        var relit = SocialGenerationRules.Prompt(SocialGenerationKind.Relight, SocialGenerationRules.OwnPrompt, null, "Moonlight, the pool lit from below.");
        relit.ShouldBe($"Moonlight, the pool lit from below. {SocialGenerationRules.KeepTheBuilding} No people, no text, no logos.");

        var staged = SocialGenerationRules.Prompt(SocialGenerationKind.Stage, SocialGenerationRules.OwnPrompt, null, "Japandi, oak and linen.");
        staged.ShouldBe($"Japandi, oak and linen. {SocialGenerationRules.KeepTheRoom} No people, no text, no logos.");
    }

    [Fact]
    public void One_s_own_prompt_is_sent_as_the_prompt()
    {
        var request = SocialGenerationRules.Request(
            SocialGenerationKind.Relight, SocialGenerationRules.OwnPrompt, null, null, "https://store.example/a.jpg", null, 1200, 800, "edit-model",
            "Moonlight.");

        request.Body["prompt"]!.GetValue<string>().ShouldStartWith("Moonlight. ");
    }

    [Fact]
    public void A_video_starts_on_the_picture_ends_on_the_second_and_has_no_sound()
    {
        var request = SocialGenerationRules.Request(
            SocialGenerationKind.Transition, "smooth", 10, null, Picture, Second, 3000, 2000, "kling-video/v3.0/std/image-to-video");

        request.EndpointId.ShouldBe("kling-video/v3.0/std/image-to-video");
        (request.Body["image_url"]!.GetValue<string>(), request.Body["last_image_url"]!.GetValue<string>()).ShouldBe((Picture, Second));
        (request.Body["duration"]!.GetValue<int>(), request.Body["sound"]!.GetValue<string>()).ShouldBe((10, "off"));
        request.Body.ContainsKey("aspect_ratio").ShouldBeFalse();

        SocialGenerationRules.Request(SocialGenerationKind.Animate, "rise", 5, null, Picture, null, 3000, 2000, "video")
            .Body.ContainsKey("last_image_url").ShouldBeFalse();
    }

    [Fact]
    public void A_picture_is_edited_in_the_shape_nearest_its_own_at_2k()
    {
        var request = SocialGenerationRules.Request(SocialGenerationKind.Stage, "classic", null, null, Picture, null, 2000, 2500, "edit");

        request.Body["image_urls"]!.AsArray().Select(u => u!.GetValue<string>()).ShouldBe([Picture]);
        (request.Body["aspect_ratio"]!.GetValue<string>(), request.Body["resolution"]!.GetValue<string>()).ShouldBe(("7:9", "2k"));
        request.Body.ContainsKey("duration").ShouldBeFalse();
    }

    [Theory]
    [InlineData(3000, 2000, "3:2")]
    [InlineData(1920, 1080, "16:9")]
    [InlineData(1000, 1000, "1:1")]
    [InlineData(1080, 1920, "9:16")]
    [InlineData(1080, 1350, "7:9")]
    [InlineData(4000, 1000, "21:9")]
    [InlineData(0, 0, "1:1")]
    public void The_nearest_shape_treats_wide_and_tall_alike(int width, int height, string shape)
        => SocialGenerationRules.NearestShape(width, height).ShouldBe(shape);

    [Fact]
    public void A_job_goes_to_the_video_or_the_picture_model()
    {
        SocialGenerationRules.ModelFor(SocialGenerationKind.Animate, "video", "edit").ShouldBe("video");
        SocialGenerationRules.ModelFor(SocialGenerationKind.Transition, "video", "edit").ShouldBe("video");
        SocialGenerationRules.ModelFor(SocialGenerationKind.Relight, "video", "edit").ShouldBe("edit");
        SocialGenerationRules.ModelFor(SocialGenerationKind.Stage, "video", "edit").ShouldBe("edit");
    }

    [Fact]
    public void What_is_made_is_named_after_its_source_and_what_was_done_and_fits_a_name()
    {
        SocialGenerationRules.ResultName(SocialGenerationKind.Relight, "golden_hour", "Villa Rizk - pool").ShouldBe("Villa Rizk - pool (golden hour)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Transition, "day_to_night", "Villa Rizk").ShouldBe("Villa Rizk (day to night)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Transition, "smooth", "Villa Rizk").ShouldBe("Villa Rizk (transition)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Animate, "orbit", "Lobby").ShouldBe("Lobby (animated)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Stage, "classic", "Lobby").ShouldBe("Lobby (staged)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Relight, SocialGenerationRules.OwnPrompt, "Lobby").ShouldBe("Lobby (relit)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Transition, SocialGenerationRules.OwnPrompt, "Lobby").ShouldBe("Lobby (transition)");
        SocialGenerationRules.ResultName(SocialGenerationKind.Animate, SocialGenerationRules.OwnPrompt, "Lobby").ShouldBe("Lobby (animated)");

        var named = SocialGenerationRules.ResultName(SocialGenerationKind.Transition, "smooth", new string('a', 400));
        named.Length.ShouldBe(SocialMediaRules.MaxNameLength);
        named.ShouldEndWith(" (transition)");
    }

    [Fact]
    public void A_job_fits_the_month_up_to_the_cap_itself()
    {
        SocialGenerationRules.Fits(49.44m, 0.56m, 50m).ShouldBeTrue();
        SocialGenerationRules.Fits(49.45m, 0.56m, 50m).ShouldBeFalse();
        SocialGenerationRules.CheckCap(49.44m, 0.56m, 50m).ShouldBeNull();

        var refused = SocialGenerationRules.CheckCap(49.45m, 0.56m, 50m).ShouldNotBeNull();
        refused.Code.ShouldBe(ErrorCodes.SocialGenerationCapExceeded);
        refused.Message.ShouldBe("This would take this month's Higgsfield spending to 50.01 USD, past its cap of 50.00 USD.");
    }

    [Fact]
    public void A_plan_runs_media_stays_within_what_the_run_was_given()
    {
        SocialGenerationRules.CheckRunLimit(0.05m, 0.55m, 0.60m).ShouldBeNull();

        var refused = SocialGenerationRules.CheckRunLimit(0.05m, 0.56m, 0.60m).ShouldNotBeNull();
        refused.Code.ShouldBe(ErrorCodes.SocialGenerationRunLimit);
        refused.Message.ShouldBe("This would take this plan's media to 0.61 USD, past the 0.60 USD it was given.");
    }

    [Theory]
    [InlineData("https://cdn.higgsfield.ai/abc/result.mp4", true)]
    [InlineData("https://higgsfield.ai/result.png", true)]
    [InlineData("http://cdn.higgsfield.ai/result.mp4", false)]
    [InlineData("https://higgsfield.ai.example.com/result.mp4", false)]
    [InlineData("https://evilhiggsfield.ai/result.mp4", false)]
    [InlineData("https://user:pass@cdn.higgsfield.ai/result.mp4", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("not a link", false)]
    public void What_was_made_is_fetched_only_over_https_from_Higgsfield_s_own_hosts(string url, bool allowed)
        => SocialGenerationRules.IsAllowedResult(url, ["higgsfield.ai"]).ShouldBe(allowed);

    [Fact]
    public void What_was_made_is_known_by_its_first_bytes_never_by_its_name()
    {
        byte[] mp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2'];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1];
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
        byte[] html = "<html><body>"u8.ToArray();

        SocialGenerationRules.ResultTypeOf(video: true, mp4)!.ContentType.ShouldBe("video/mp4");
        SocialGenerationRules.ResultTypeOf(video: true, jpeg).ShouldBeNull();
        SocialGenerationRules.ResultTypeOf(video: false, jpeg)!.ContentType.ShouldBe("image/jpeg");
        SocialGenerationRules.ResultTypeOf(video: false, png)!.ContentType.ShouldBe("image/png");
        SocialGenerationRules.ResultTypeOf(video: false, mp4).ShouldBeNull();
        SocialGenerationRules.ResultTypeOf(video: false, html).ShouldBeNull();
    }

    [Fact]
    public void Long_words_are_cut_to_fit_their_column()
    {
        SocialGenerationRules.Trim("short", 300).ShouldBe("short");
        SocialGenerationRules.Trim(new string('x', 400), SocialGenerationRules.MaxErrorLength).Length.ShouldBe(300);
    }
}
