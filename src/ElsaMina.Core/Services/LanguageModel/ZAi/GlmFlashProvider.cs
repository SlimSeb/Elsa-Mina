using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;

namespace ElsaMina.Core.Services.LanguageModel.ZAi;

public class GlmFlashProvider : ZAiLanguageModelProvider
{
    public GlmFlashProvider(IHttpService httpService, IConfiguration configuration) : base(httpService,
        configuration)
    {
    }

    // Free. glm-4.7-flash is free too, but was overloaded far more often in December 2026
    protected override string Model => "glm-4.5-flash";
}
