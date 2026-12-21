using Ecom.Api.Ai;
using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public sealed class AssistantNameTests
{
    [Fact]
    public void The_assistant_is_called_MOSA_AI_unless_the_store_picks_another_name()
    {
        Assert.Equal("MOSA AI", new AiConfig().AssistantName);
        Assert.Equal("MOSA AI", new AiConfigRequest().AssistantName);
    }

    [Fact]
    public void There_is_no_switch_that_turns_the_assistant_off()
    {
        // The assistant serves the shoppers of every store, so neither the stored setting nor what a store may send has an "enabled" field.
        Assert.Null(typeof(AiConfig).GetProperty("IsEnabled"));
        Assert.Null(typeof(AiConfigRequest).GetProperty("IsEnabled"));
        Assert.Null(typeof(AiConfigDto).GetProperty("IsEnabled"));
        Assert.Null(typeof(ChatPublicStatus).GetProperty("Enabled"));
    }

    [Fact]
    public void Staff_reasons_are_fixed_texts_the_store_inbox_can_translate()
    {
        Assert.Equal("Customer asked to talk to staff", ChatService.ReasonCustomerWroteToStaff);
        Assert.Equal("Customer wrote to staff again", ChatService.ReasonCustomerWroteAgain);
    }
}
