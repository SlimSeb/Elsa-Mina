using System.Text.Json.Nodes;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.LanguageModel.Google;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.LanguageModel;

public class GeminiToolCallingTest
{
    private IHttpService _httpService;
    private IConfiguration _configuration;
    private GeminiFlashProvider _provider;
    private string _sentBody;

    [SetUp]
    public void SetUp()
    {
        _httpService = Substitute.For<IHttpService>();
        _configuration = Substitute.For<IConfiguration>();
        _configuration.GeminiApiKey.Returns("gemini-key");
        _provider = new GeminiFlashProvider(_configuration, _httpService);
        _httpService.SendAsync<GeminiResponseDto>(
                Arg.Do<HttpRequest>(request =>
                    _sentBody = request.Body.CreateContent().ReadAsStringAsync().GetAwaiter().GetResult()),
                Arg.Any<CancellationToken>())
            .Returns(Respond([new CandidatePart { Text = "Hi" }]));
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldReturnNull_WhenApiKeyIsMissing()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns(string.Empty);

        // Act
        var response = await _provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldDeclareTheTools()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            SystemPrompt = "You are Elsa.",
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "Garchomp?" }],
            Tools = [new LanguageModelTool("pokemon_info", "Looks up a Pokémon",
                """{ "type": "object", "properties": { "pokemon": { "type": "string" } } }""")]
        };

        // Act
        await _provider.AskWithToolsAsync(request);

        // Assert
        var body = JsonNode.Parse(_sentBody);
        var declaration = body["tools"][0]["functionDeclarations"][0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(declaration["name"].GetValue<string>(), Is.EqualTo("pokemon_info"));
            Assert.That(declaration["description"].GetValue<string>(), Is.EqualTo("Looks up a Pokémon"));
            Assert.That(declaration["parameters"]["properties"]["pokemon"]["type"].GetValue<string>(),
                Is.EqualTo("string"));
            Assert.That(body["system_instruction"]["parts"][0]["text"].GetValue<string>(),
                Is.EqualTo("You are Elsa."));
        }
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldDeclareAToolWithoutParameters_WhenItTakesNoArguments()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "Stop laddering" }],
            Tools = [new LanguageModelTool("stop_laddering", "Stops laddering",
                """{ "type": "object", "properties": {} }""")]
        };

        // Act
        await _provider.AskWithToolsAsync(request);

        // Assert
        var declaration = JsonNode.Parse(_sentBody)["tools"][0]["functionDeclarations"][0].AsObject();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(declaration["name"].GetValue<string>(), Is.EqualTo("stop_laddering"));
            Assert.That(declaration.ContainsKey("parameters"), Is.False);
        }
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldSendTheCallsWithTheirSignatures_AndTheirResultsInOneTurn()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            InputConversation =
            [
                new LanguageModelMessage { Role = MessageRole.User, Content = "Garchomp and Dragapult?" },
                new LanguageModelMessage
                {
                    Role = MessageRole.Agent,
                    ToolCalls =
                    [
                        new LanguageModelToolCall
                        {
                            Name = "pokemon_info", ArgumentsJson = """{"pokemon":"garchomp"}""", Signature = "sig"
                        },
                        new LanguageModelToolCall { Name = "pokemon_info", ArgumentsJson = """{"pokemon":"dragapult"}""" }
                    ]
                },
                new LanguageModelMessage { Role = MessageRole.Tool, ToolName = "pokemon_info", Content = "Garchomp" },
                new LanguageModelMessage { Role = MessageRole.Tool, ToolName = "pokemon_info", Content = "Dragapult" }
            ]
        };

        // Act
        await _provider.AskWithToolsAsync(request);

        // Assert
        var contents = JsonNode.Parse(_sentBody)["contents"].AsArray();
        var modelParts = contents[1]["parts"].AsArray();
        var resultParts = contents[2]["parts"].AsArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(contents, Has.Count.EqualTo(3));
            Assert.That(contents[1]["role"].GetValue<string>(), Is.EqualTo("model"));
            Assert.That(modelParts[0]["functionCall"]["args"]["pokemon"].GetValue<string>(), Is.EqualTo("garchomp"));
            Assert.That(modelParts[0]["thoughtSignature"].GetValue<string>(), Is.EqualTo("sig"));
            Assert.That(modelParts[0].AsObject().ContainsKey("text"), Is.False);
            Assert.That(modelParts[1].AsObject().ContainsKey("thoughtSignature"), Is.False);
            Assert.That(contents[2]["role"].GetValue<string>(), Is.EqualTo("user"));
            Assert.That(resultParts, Has.Count.EqualTo(2));
            Assert.That(resultParts[1]["functionResponse"]["response"]["result"].GetValue<string>(),
                Is.EqualTo("Dragapult"));
        }
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldReadTheTextAndTheCalls_WithoutTheThoughts()
    {
        // Arrange
        _httpService.SendAsync<GeminiResponseDto>(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>())
            .Returns(Respond([
                new CandidatePart { Text = "Thinking about it", Thought = true },
                new CandidatePart { Text = "Let me check." },
                new CandidatePart
                {
                    FunctionCall = new GeminiFunctionCallDto
                    {
                        Name = "pokemon_info", Args = JsonNode.Parse("""{"pokemon":"garchomp"}""")
                    },
                    ThoughtSignature = "sig"
                }
            ]));

        // Act
        var response = await _provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        var toolCall = response.ToolCalls.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Text, Is.EqualTo("Let me check."));
            Assert.That(toolCall.Name, Is.EqualTo("pokemon_info"));
            Assert.That(toolCall.ArgumentsJson, Is.EqualTo("""{"pokemon":"garchomp"}"""));
            Assert.That(toolCall.Signature, Is.EqualTo("sig"));
            Assert.That(toolCall.Id, Has.Length.EqualTo(9));
        }
    }

    private static HttpResponse<GeminiResponseDto> Respond(List<CandidatePart> parts)
    {
        return new HttpResponse<GeminiResponseDto>
        {
            Data = new GeminiResponseDto
            {
                Candidates = [new Candidate { Content = new CandidateContent { Parts = parts } }]
            }
        };
    }
}
