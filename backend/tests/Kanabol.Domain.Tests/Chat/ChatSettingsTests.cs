using Kanabol.Domain.Chat;

namespace Kanabol.Domain.Tests.Chat;

/// <summary>SPEC section 25.2: one row, with no model until the Admin chooses one, and who chose it and when.</summary>
public sealed class ChatSettingsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Default_IsTheOneRow_WithNoModelChosen()
    {
        var settings = ChatSettings.Default();

        settings.Id.Should().Be(ChatSettings.TheId);
        (settings.DefaultModel, settings.UpdatedAt, settings.UpdatedById).Should().Be(((string?)null, (DateTimeOffset?)null, (Guid?)null));
    }

    [Fact]
    public void ChooseDefaultModel_KeepsTheModel_WhoAndWhen()
    {
        var settings = ChatSettings.Default();
        var admin = Guid.CreateVersion7();

        settings.ChooseDefaultModel("claude-sonnet-5-5", admin, _now);

        (settings.DefaultModel, settings.UpdatedAt, settings.UpdatedById).Should().Be(("claude-sonnet-5-5", _now, admin));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void ChooseDefaultModel_WithoutAModel_IsRefused(string model)
    {
        var choosing = () => ChatSettings.Default().ChooseDefaultModel(model, Guid.CreateVersion7(), _now);

        choosing.Should().Throw<ArgumentException>();
    }
}
