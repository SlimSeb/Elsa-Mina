using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The networks exported by tools/teambuilder/export_bot.py, on one thread. Each session is loaded the first time it is
/// needed: the server has little memory to spare, and most days nobody builds a team.
/// </summary>
public sealed class OnnxTeamNetworks : ITeamNetworks, IDisposable
{
    private const int TOKENS = TeamVocabulary.TOKEN_COUNT;

    private readonly Lazy<InferenceSession> _completion;
    private readonly Lazy<InferenceSession> _encoder;
    private readonly Lazy<InferenceSession> _comparison;

    public OnnxTeamNetworks(TeamBuilderOptions options)
    {
        _completion = Load(options.CompletionPath);
        _encoder = Load(options.WinEncoderPath);
        _comparison = Load(options.WinComparisonPath);
    }

    public float[] Complete(long[] tokens, int count, long month, long rating)
    {
        using var results = _completion.Value.Run([
            NamedOnnxValue.CreateFromTensor("tokens", new DenseTensor<long>(tokens, [count, TOKENS])),
            NamedOnnxValue.CreateFromTensor("month", Repeat(month, count)),
            NamedOnnxValue.CreateFromTensor("rating", Repeat(rating, count))
        ]);
        return results[0].AsTensor<float>().ToArray();
    }

    public float[] EncodeTeams(long[] tokens, int count)
    {
        using var results = _encoder.Value.Run([
            NamedOnnxValue.CreateFromTensor("tokens", new DenseTensor<long>(tokens, [count, TOKENS]))
        ]);
        return results[0].AsTensor<float>().ToArray();
    }

    public double[] Compare(float[] ones, float[] twos, int count)
    {
        var width = ones.Length / count / TeamVocabulary.POKEMON_COUNT;
        int[] shape = [count, TeamVocabulary.POKEMON_COUNT, width];
        using var results = _comparison.Value.Run([
            NamedOnnxValue.CreateFromTensor("one", new DenseTensor<float>(ones, shape)),
            NamedOnnxValue.CreateFromTensor("two", new DenseTensor<float>(twos, shape))
        ]);
        return results[0].AsEnumerable<float>().Select(logit => 1 / (1 + Math.Exp(-logit))).ToArray();
    }

    public void Dispose()
    {
        foreach (var session in new[] { _completion, _encoder, _comparison }.Where(session => session.IsValueCreated))
        {
            session.Value.Dispose();
        }
    }

    private static DenseTensor<long> Repeat(long value, int count) =>
        new(Enumerable.Repeat(value, count).ToArray(), [count]);

    private static Lazy<InferenceSession> Load(string path) => new(() =>
    {
        using var options = new SessionOptions();
        options.IntraOpNumThreads = 1;
        // Batches come and go in size: without the arena, their memory goes back to the system
        options.EnableCpuMemArena = false;
        return new InferenceSession(path, options);
    });
}
