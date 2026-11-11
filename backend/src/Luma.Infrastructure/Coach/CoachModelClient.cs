using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Coach;

public sealed record CoachTurn(bool FromUser, string Text);

public enum CoachOutcome
{
    Answered,
    Declined,
    Unavailable,
}

public sealed record CoachModelReply(CoachOutcome Outcome, string? Text);

/// <summary>The language model behind the AI Coach. Mocked in tests.</summary>
public interface ICoachModelClient
{
    Task<CoachModelReply> ReplyAsync(string systemPrompt, IReadOnlyList<CoachTurn> conversation, CancellationToken ct);
}

public sealed class AnthropicOptions
{
    /// <summary>Server-side only (user-secrets / environment). Never sent to the mobile app.</summary>
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "claude-opus-5-5";
    public int MaxTokens { get; set; } = 4000;
}

/// <summary>
/// Claude via the official Anthropic SDK. Server-side refusal fallback is enabled so a policy
/// decline is re-served by a fallback model inside the same call; if the reply is still a refusal
/// the coach reports it as declined instead of showing partial text.
/// </summary>
public sealed class AnthropicCoachModelClient(IOptions<AnthropicOptions> options, ILogger<AnthropicCoachModelClient> log) : ICoachModelClient
{
    private readonly Lazy<AnthropicClient?> client = new(() =>
        string.IsNullOrWhiteSpace(options.Value.ApiKey) ? null : new AnthropicClient { ApiKey = options.Value.ApiKey });

    public async Task<CoachModelReply> ReplyAsync(string systemPrompt, IReadOnlyList<CoachTurn> conversation, CancellationToken ct)
    {
        if (client.Value is not { } c)
        {
            log.LogWarning("Anthropic API key not configured; AI Coach unavailable.");
            return new(CoachOutcome.Unavailable, null);
        }

        var messages = conversation.Select(t => t.FromUser
            ? (BetaMessageParam)new BetaUserMessageParam { Content = t.Text }
            : new BetaAssistantMessageParam { Content = t.Text }).ToList();

        try
        {
            var response = await c.Beta.Messages.Create(new MessageCreateParams
            {
                Model = options.Value.Model,
                MaxTokens = options.Value.MaxTokens,
                System = systemPrompt,
                Messages = messages,
                OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
                Fallbacks = new Default(),
            }, ct);

            if (response.StopReason == "refusal")
            {
                return new(CoachOutcome.Declined, null);
            }

            var text = string.Join("\n", response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text)).Trim();
            return text.Length == 0 ? new(CoachOutcome.Unavailable, null) : new(CoachOutcome.Answered, text);
        }
        catch (AnthropicRateLimitException ex)
        {
            log.LogWarning(ex, "AI Coach rate limited.");
            return new(CoachOutcome.Unavailable, null);
        }
        catch (Anthropic4xxException ex)
        {
            log.LogError(ex, "AI Coach request rejected.");
            return new(CoachOutcome.Unavailable, null);
        }
        catch (AnthropicApiException ex)
        {
            log.LogError(ex, "AI Coach request failed.");
            return new(CoachOutcome.Unavailable, null);
        }
    }
}
