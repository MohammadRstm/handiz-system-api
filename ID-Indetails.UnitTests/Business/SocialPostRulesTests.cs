using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Implementation;
using Shouldly;
using SkiaSharp;

namespace ID_Indetails.UnitTests.Business;

public class SocialPostRulesTests
{
    private static PostTargetFacts Instagram(SocialPlacement placement = SocialPlacement.Feed, string caption = "A villa above the sea.")
        => new(SocialPlatform.Instagram, placement, "@idindetails", SocialAccountStatus.Ok, caption);

    private static PostTargetFacts Facebook(SocialPlacement placement = SocialPlacement.Feed, string caption = "A villa above the sea.")
        => new(SocialPlatform.Facebook, placement, "ID InDetails", SocialAccountStatus.Ok, caption);

    private static PostMediaFacts Picture(string name = "Pool", int width = 3000, int height = 2000, bool alt = true)
        => new(name, SocialAssetStatus.Ready, true, width, height, alt);

    private static IReadOnlyList<string> Problems(IReadOnlyList<PostTargetFacts> targets, IReadOnlyList<PostMediaFacts> media)
        => SocialPostRules.Check(targets, media, instagramPictures: 10).Problems;

    [Fact]
    public void A_picture_that_already_fits_the_feed_is_kept_whole_and_made_no_wider_than_1440()
    {
        SocialPostRules.Fit(3000, 2000, SocialShape.Feed).ShouldBe(new PictureFit(0, 0, 3000, 2000, 1440, 960));
        SocialPostRules.Fit(1000, 1000, SocialShape.Feed).ShouldBe(new PictureFit(0, 0, 1000, 1000, 1000, 1000));
    }

    [Fact]
    public void A_picture_taller_than_4_to_5_loses_its_top_and_bottom_evenly()
        => SocialPostRules.Fit(2000, 4000, SocialShape.Feed).ShouldBe(new PictureFit(0, 750, 2000, 2500, 1440, 1800));

    [Fact]
    public void A_picture_wider_than_1_91_to_1_loses_its_sides_evenly()
        => SocialPostRules.Fit(4000, 1000, SocialShape.Feed).ShouldBe(new PictureFit(1045, 0, 1910, 1000, 1440, 754));

    [Fact]
    public void A_story_is_cut_to_9_by_16_and_made_1080_wide()
    {
        SocialPostRules.Fit(3000, 2000, SocialShape.Vertical).ShouldBe(new PictureFit(937, 0, 1125, 2000, 1080, 1920));
        SocialPostRules.Fit(1080, 2400, SocialShape.Vertical).ShouldBe(new PictureFit(0, 240, 1080, 1920, 1080, 1920));
    }

    [Fact]
    public void The_fitted_picture_is_a_jpeg_of_that_size_on_white()
    {
        using var bitmap = new SKBitmap(2000, 4000);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
        }

        using var png = bitmap.PeekPixels().Encode(SKEncodedImageFormat.Png, 100)!;

        var (jpeg, width, height) = SocialRenderer.Render(png.ToArray(), SocialShape.Feed)!.Value;

        (width, height).ShouldBe((1440, 1800));
        using var codec = SKCodec.Create(new MemoryStream(jpeg))!;
        (codec.Info.Width, codec.Info.Height, codec.EncodedFormat).ShouldBe((1440, 1800, SKEncodedImageFormat.Jpeg));
        using var ready = SKBitmap.Decode(jpeg);
        ready.GetPixel(10, 10).Red.ShouldBeGreaterThan((byte)250);
        ((long)jpeg.Length).ShouldBeLessThanOrEqualTo(SocialPostRules.MaxPictureBytes);
    }

    [Theory]
    [InlineData("A villa #architecture #Beirut and #تصميم", 3)]
    [InlineData("Number#1 isn't one, nor is &#39;", 0)]
    [InlineData("#one#two", 1)]
    public void Hashtags_are_counted_as_instagram_reads_them(string text, int expected)
        => SocialPostRules.Hashtags(text).ShouldBe(expected);

    [Theory]
    [InlineData("With @karim.sakr and @studio_x", 2)]
    [InlineData("Write to hello@idindetails.com", 0)]
    public void Mentions_are_counted_and_an_email_address_is_not_one(string text, int expected)
        => SocialPostRules.Mentions(text).ShouldBe(expected);

    [Fact]
    public void A_place_takes_its_own_text_or_the_post_s()
    {
        SocialPostRules.CaptionOf(" The post's ", null).ShouldBe("The post's");
        SocialPostRules.CaptionOf("The post's", "  ").ShouldBe("The post's");
        SocialPostRules.CaptionOf("The post's", " Its own ").ShouldBe("Its own");
    }

    [Fact]
    public void A_post_s_status_follows_its_places()
    {
        SocialPostRules.StatusOf([SocialTargetStatus.Published, SocialTargetStatus.Pending]).ShouldBe(SocialPostStatus.Publishing);
        SocialPostRules.StatusOf([SocialTargetStatus.Published, SocialTargetStatus.Published]).ShouldBe(SocialPostStatus.Published);
        SocialPostRules.StatusOf([SocialTargetStatus.Published, SocialTargetStatus.Failed]).ShouldBe(SocialPostStatus.PartlyPublished);
        SocialPostRules.StatusOf([SocialTargetStatus.Unknown, SocialTargetStatus.Failed]).ShouldBe(SocialPostStatus.PartlyPublished);
        SocialPostRules.StatusOf([SocialTargetStatus.Failed, SocialTargetStatus.Missed]).ShouldBe(SocialPostStatus.Failed);
    }

    [Fact]
    public void A_post_with_a_picture_and_a_place_passes()
    {
        var checks = SocialPostRules.Check([Instagram(), Facebook()], [Picture()], 10);

        checks.Problems.ShouldBeEmpty();
        checks.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void A_post_needs_somewhere_to_go()
        => Problems([], [Picture()]).ShouldBe(["Choose at least one place to post to."]);

    [Fact]
    public void Instagram_needs_a_picture_and_facebook_a_picture_or_some_text()
    {
        Problems([Instagram(), Facebook()], []).ShouldBe(["Instagram post needs at least one picture."]);
        Problems([Facebook(caption: "")], []).ShouldBe(["Facebook post needs a picture or some text."]);
    }

    [Fact]
    public void A_story_takes_exactly_one_picture()
    {
        Problems([Instagram(SocialPlacement.Story)], [Picture("One"), Picture("Two")]).ShouldBe(["Instagram story takes exactly one picture or video."]);
        Problems([Facebook(SocialPlacement.Story)], []).ShouldBe(["Facebook story takes exactly one picture or video."]);
        Problems([Instagram(SocialPlacement.Story), Facebook(SocialPlacement.Story)], [Picture()]).ShouldBeEmpty();
    }

    [Fact]
    public void Instagram_s_limits_are_checked_on_its_own_text()
    {
        var lengthy = new string('a', 2201);
        var tags = string.Join(' ', Enumerable.Range(1, 31).Select(i => $"#tag{i}"));
        var people = string.Join(' ', Enumerable.Range(1, 21).Select(i => $"@person{i}"));

        Problems([Instagram(caption: lengthy)], [Picture()]).ShouldBe(["Instagram post: the caption is 2,201 characters; Instagram takes 2,200."]);
        Problems([Instagram(caption: tags)], [Picture()]).ShouldBe(["Instagram post: the caption has 31 hashtags; Instagram takes 30."]);
        Problems([Instagram(caption: people)], [Picture()]).ShouldBe(["Instagram post: the caption mentions 21 accounts; Instagram takes 20."]);
        // Facebook takes all three
        Problems([Facebook(caption: lengthy + tags + people)], [Picture()]).ShouldBeEmpty();
    }

    [Fact]
    public void Instagram_takes_only_so_many_pictures_and_none_too_small()
    {
        var eleven = Enumerable.Range(1, 11).Select(i => Picture($"Picture {i}")).ToList();

        Problems([Instagram()], eleven).ShouldBe(["Instagram post takes at most 10 pictures in one post."]);
        Problems([Facebook()], eleven).ShouldBeEmpty();
        Problems([Instagram()], [Picture("Icon", 300, 300)])
            .ShouldBe(["Icon is too small for Instagram, which takes pictures at least 320 pixels wide."]);
    }

    [Fact]
    public void A_picture_must_be_ready_and_still_in_storage()
    {
        var preparing = new PostMediaFacts("New", SocialAssetStatus.Processing, false, null, null, true);
        var gone = new PostMediaFacts("Old", SocialAssetStatus.Ready, false, 3000, 2000, true);

        Problems([Facebook()], [preparing, gone]).ShouldBe(
        [
            "New is still being prepared.",
            "Old is no longer in storage. Take it out of the post, or add it to the library again.",
        ]);
    }

    [Fact]
    public void Scheduling_through_Proton_lets_pictures_still_being_prepared_pass_but_nothing_else()
    {
        var preparing = new PostMediaFacts("New", SocialAssetStatus.Processing, false, null, null, true);
        var gone = new PostMediaFacts("Old", SocialAssetStatus.Ready, false, 3000, 2000, true);

        SocialPostRules.BesidesPreparing(Problems([Facebook()], [preparing])).ShouldBeEmpty();
        SocialPostRules.BesidesPreparing(Problems([Facebook()], [preparing, gone]))
            .ShouldBe(["Old is no longer in storage. Take it out of the post, or add it to the library again."]);
    }

    [Fact]
    public void An_account_that_needs_attention_or_is_gone_stops_the_post()
    {
        var broken = Instagram() with { AccountStatus = SocialAccountStatus.NeedsAttention };
        var gone = Facebook() with { AccountStatus = SocialAccountStatus.Disconnected };

        Problems([broken, gone], [Picture()]).ShouldBe(
        [
            "@idindetails needs attention before anything can be published to it (Accounts says what).",
            "ID InDetails is no longer connected.",
        ]);
    }

    [Fact]
    public void Pictures_without_a_description_are_worth_a_look_but_stop_nothing()
    {
        var checks = SocialPostRules.Check([Facebook()], [Picture(alt: false), Picture("Two", alt: false), Picture("Three")], 10);

        checks.Problems.ShouldBeEmpty();
        checks.Warnings.ShouldBe(["2 pictures have no description for people who can't see them."]);
    }

    [Fact]
    public void The_AI_label_follows_the_media_until_a_person_chooses()
    {
        SocialPostRules.AiLabelOn(null, anyGenerated: true).ShouldBeTrue();
        SocialPostRules.AiLabelOn(null, anyGenerated: false).ShouldBeFalse();
        SocialPostRules.AiLabelOn(false, anyGenerated: true).ShouldBeFalse();
        SocialPostRules.AiLabelOn(true, anyGenerated: false).ShouldBeTrue();
    }

    [Fact]
    public void Taking_the_AI_label_off_media_made_with_AI_warns_only_when_it_goes_to_Instagram()
    {
        var made = Picture("Terrace (dusk)") with { Generated = true };

        SocialPostRules.Check([Instagram()], [made], 10, aiLabel: false).Warnings.ShouldBe([SocialPostRules.AiLabelOffWarning]);
        SocialPostRules.Check([Instagram()], [made], 10, aiLabel: false).Problems.ShouldBeEmpty();
        SocialPostRules.Check([Instagram()], [made], 10).Warnings.ShouldBeEmpty();
        SocialPostRules.Check([Instagram()], [made], 10, aiLabel: true).Warnings.ShouldBeEmpty();
        SocialPostRules.Check([Facebook()], [made], 10, aiLabel: false).Warnings.ShouldBeEmpty();
        SocialPostRules.Check([Instagram()], [Picture()], 10, aiLabel: false).Warnings.ShouldBeEmpty();
    }
}
