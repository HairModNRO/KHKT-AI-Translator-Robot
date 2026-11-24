using TranslatorProxy.History;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Robots;

namespace TranslatorProxy.Tests;

public class PipelineCostTests
{
    sealed class CostStt(double? cost) : ISpeechToText
    {
        public Task<SttResult> TranscribeAsync(short[] pcm, RobotSettings settings, IReadOnlyList<ContextTurn> history, CancellationToken ct) =>
            Task.FromResult(new SttResult("Xin chào", "vi", cost));
    }

    [Theory]
    [InlineData(0.00021)]
    [InlineData(null)]
    public async Task Run_CarriesSttCostIntoResult(double? cost)
    {
        var pipeline = new TranslationPipeline(new PassthroughPreprocessor(), new CostStt(cost), new MockTranslator(), new MockTextToSpeech());
        var r = await pipeline.RunAsync(new short[16000], RobotSettings.Default, [], default);
        Assert.Equal("Xin chào", r.SourceText);
        Assert.Equal(cost, r.Cost);
    }
}
