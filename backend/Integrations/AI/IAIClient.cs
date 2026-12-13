namespace Reunio.Api.Integrations.AI;

/// <summary>
/// Gateway to the AI provider (e.g. Azure OpenAI). The backend owns candidate selection and
/// thresholds; the AI only scores the candidates it is given and describes the animal's condition.
/// The result is UNTRUSTED: PostAnalysisService drops unknown ids and clamps scores before use.
/// </summary>
public interface IAIClient
{
    Task<AIAnalysisResult> AnalyzeAsync(AIAnalysisRequest request, CancellationToken cancellationToken);
}
