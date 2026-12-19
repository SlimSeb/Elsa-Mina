using System.Text.Json;
using System.Text.Json.Nodes;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.LanguageModel.ChatCompletions;

namespace ElsaMina.UnitTests.Core.Services.LanguageModel;

public class ChatCompletionsToolsMapperTest
{
    private static readonly string[] ROLES = ["system", "user", "assistant", "tool"];

    [Test]
    public void Test_BuildRequest_ShouldWriteTheConversationAndTheTools_InTheChatCompletionsFormat()
    {
        // Arrange
        var toolCall = new LanguageModelToolCall { Name = "pokemon_info", ArgumentsJson = """{"pokemon":"garchomp"}""" };
        var request = new LanguageModelRequest
        {
            SystemPrompt = "You are Elsa.",
            InputConversation =
            [
                new LanguageModelMessage { Role = MessageRole.User, Content = "Garchomp?" },
                new LanguageModelMessage { Role = MessageRole.Agent, ToolCalls = [toolCall] },
                new LanguageModelMessage
                {
                    Role = MessageRole.Tool, ToolCallId = toolCall.Id, ToolName = "pokemon_info", Content = "Dragon"
                }
            ],
            Tools = [new LanguageModelTool("pokemon_info", "Looks up a Pokémon", """{ "type": "object" }""")]
        };

        // Act
        var body = JsonNode.Parse(JsonSerializer.Serialize(ChatCompletionsToolsMapper.BuildRequest("model-x", request)));

        // Assert
        var messages = body["messages"].AsArray();
        var sentCall = messages[2]["tool_calls"][0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(body["model"].GetValue<string>(), Is.EqualTo("model-x"));
            Assert.That(messages.Select(message => message["role"].GetValue<string>()),
                Is.EqualTo(ROLES));
            Assert.That(sentCall["id"].GetValue<string>(), Is.EqualTo(toolCall.Id));
            Assert.That(sentCall["type"].GetValue<string>(), Is.EqualTo("function"));
            Assert.That(sentCall["function"]["arguments"].GetValue<string>(), Is.EqualTo("""{"pokemon":"garchomp"}"""));
            Assert.That(messages[3]["tool_call_id"].GetValue<string>(), Is.EqualTo(toolCall.Id));
            Assert.That(messages[3]["content"].GetValue<string>(), Is.EqualTo("Dragon"));
            Assert.That(body["tools"][0]["function"]["name"].GetValue<string>(), Is.EqualTo("pokemon_info"));
            Assert.That(body["tools"][0]["function"]["parameters"]["type"].GetValue<string>(), Is.EqualTo("object"));
        }
    }

    [Test]
    public void Test_BuildRequest_ShouldLeaveOutTheTools_WhenThereAreNone()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "Hi" }]
        };

        // Act
        var body = JsonNode.Parse(JsonSerializer.Serialize(ChatCompletionsToolsMapper.BuildRequest("model-x", request)));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(body.AsObject().ContainsKey("tools"), Is.False);
            Assert.That(body["messages"][0].AsObject().ContainsKey("tool_calls"), Is.False);
        }
    }

    [Test]
    public void Test_ReadResponse_ShouldReadTheTextAndTheCalls_WithArgumentsWrittenAsAString()
    {
        // Arrange
        var response = Deserialize("""
            { "choices": [ { "message": { "content": "Checking.", "tool_calls": [
              { "id": "call_123", "type": "function", "function": { "name": "pokemon_info", "arguments": "{\"pokemon\":\"garchomp\"}" } }
            ] } } ] }
            """);

        // Act
        var result = ChatCompletionsToolsMapper.ReadResponse(response);

        // Assert
        var toolCall = result.ToolCalls.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Text, Is.EqualTo("Checking."));
            Assert.That(toolCall.Name, Is.EqualTo("pokemon_info"));
            Assert.That(toolCall.ArgumentsJson, Is.EqualTo("""{"pokemon":"garchomp"}"""));
            Assert.That(toolCall.Id, Is.Not.EqualTo("call_123"));
        }
    }

    [Test]
    public void Test_ReadResponse_ShouldReadArgumentsGivenAsAnObject_AndContentGivenAsChunks()
    {
        // Arrange
        var response = Deserialize("""
            { "choices": [ { "message": {
              "content": [ { "type": "thinking", "thinking": [] }, { "type": "text", "text": "Done" } ],
              "tool_calls": [ { "id": "abc", "function": { "name": "start_game", "arguments": { "game": "wordle" } } } ]
            } } ] }
            """);

        // Act
        var result = ChatCompletionsToolsMapper.ReadResponse(response);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Text, Is.EqualTo("Done"));
            Assert.That(JsonNode.Parse(result.ToolCalls.Single().ArgumentsJson)["game"].GetValue<string>(),
                Is.EqualTo("wordle"));
        }
    }

    [Test]
    public void Test_ReadResponse_ShouldTrimTheText_WhenTheModelStartsWithALineBreak()
    {
        // Act
        var result = ChatCompletionsToolsMapper.ReadResponse(Deserialize(
            """{"choices":[{"message":{"role":"assistant","content":"\nYou can play Wordle. \n"}}]}"""));

        // Assert
        Assert.That(result.Text, Is.EqualTo("You can play Wordle."));
    }

    [Test]
    public void Test_ReadResponse_ShouldReturnNull_WhenThereIsNoChoice()
    {
        // Act
        var result = ChatCompletionsToolsMapper.ReadResponse(new ChatCompletionsResponseDto { Choices = [] });

        // Assert
        Assert.That(result, Is.Null);
    }

    private static ChatCompletionsResponseDto Deserialize(string json)
    {
        return JsonSerializer.Deserialize<ChatCompletionsResponseDto>(json);
    }
}
