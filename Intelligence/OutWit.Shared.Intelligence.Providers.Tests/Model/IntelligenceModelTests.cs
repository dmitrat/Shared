using OutWit.Common.Utils;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Tests.Model
{
    [TestFixture]
    public sealed class IntelligenceModelTests
    {
        #region Model Tests

        [Test]
        public void ARequestIsComparedByValueAndClonedWhollyTest()
        {
            var request = new IntelligenceRequest
            {
                Label = "planning", Instructions = "i", Content = "c", Schema = "{}", MaximumOutputTokens = 100, ModelId = "m",
                Reasoning = IntelligenceReasoning.Low, Temperature = 0.7, Seed = 7
            };
            var clone = request.Clone();
            Assert.Multiple(() =>
            {
                Assert.That(clone.Is(request), Is.True);
                Assert.That(clone, Is.Not.SameAs(request));
                Assert.That((clone.Reasoning, clone.Temperature, clone.Seed), Is.EqualTo((IntelligenceReasoning.Low, (double?)0.7, (int?)7)));
                Assert.That(request.With(item => item.Content, "other").Is(request), Is.False);
                Assert.That(request.With(item => item.Label, null).Is(request), Is.False);
                Assert.That(request.With(item => item.Reasoning, IntelligenceReasoning.None).Is(request), Is.False);
                Assert.That(request.With(item => item.Temperature, null).Is(request), Is.False);
                Assert.That(request.With(item => item.Temperature, 0.2).Is(request), Is.False);
                Assert.That(request.With(item => item.Seed, 8).Is(request), Is.False);
                Assert.That(new IntelligenceRequest().Reasoning, Is.EqualTo(IntelligenceReasoning.Default), "a request leaves the provider's choice unless it says otherwise");
            });
        }

        [Test]
        public void AResponseADescriptorAndAConnectionAreComparedByValueTest()
        {
            var response = new IntelligenceResponse { Stop = IntelligenceStopKind.OutputLimit, Text = "t", ModelId = "m", InputTokens = 1, OutputTokens = 2 };
            var descriptor = new IntelligenceDescriptor { ProviderKey = "k", DisplayName = "d", DefaultModelId = "m" };
            var connection = new IntelligenceConnection { BaseUrl = "https://x.example", ModelId = "m", MaximumRetries = 3, RequestTimeout = TimeSpan.FromSeconds(5) };
            Assert.Multiple(() =>
            {
                Assert.That(response.Clone().Is(response), Is.True);
                Assert.That(response.With(item => item.Stop, IntelligenceStopKind.Complete).Is(response), Is.False);
                Assert.That(descriptor.Clone().Is(descriptor), Is.True);
                Assert.That(descriptor.With(item => item.DefaultModelId, "n").Is(descriptor), Is.False);
                Assert.That(connection.Clone().Is(connection), Is.True);
                Assert.That(connection.With(item => item.RequestTimeout, TimeSpan.FromSeconds(6)).Is(connection), Is.False);
            });
        }

        #endregion

        #region Connection Tests

        [Test]
        public void AConnectionNeedsOnlyAModelTest()
        {
            var connection = new IntelligenceConnection { ModelId = "claude-sonnet-5-5" };
            Assert.Multiple(() =>
            {
                Assert.That(connection.Problem(), Is.Null);
                Assert.That(connection.MaximumRetries, Is.EqualTo(IntelligenceConnection.DEFAULT_RETRIES));
                Assert.That(connection.RequestTimeout, Is.EqualTo(IntelligenceConnection.DEFAULT_REQUEST_TIMEOUT));
                Assert.That(connection.BaseUrl, Is.Null);
            });
        }

        [TestCase("", null, 2, 90)]
        [TestCase("a model", null, 2, 90)]
        [TestCase("m", null, -1, 90)]
        [TestCase("m", null, 11, 90)]
        [TestCase("m", null, 2, 0)]
        [TestCase("m", "not a url", 2, 90)]
        [TestCase("m", "ftp://host/v1", 2, 90)]
        [TestCase("m", "/v1", 2, 90)]
        public void AnUnusableConnectionSaysWhyTest(string model, string? baseUrl, int retries, int seconds)
        {
            var connection = new IntelligenceConnection { ModelId = model, BaseUrl = baseUrl, MaximumRetries = retries, RequestTimeout = TimeSpan.FromSeconds(seconds) };
            Assert.That(connection.Problem(), Is.Not.Null.And.Not.Empty);
        }

        [TestCase("http://lab-machine.local:11434/v1")]
        [TestCase("https://api.openai.com/v1")]
        public void AnHttpOrHttpsBaseUrlIsUsableTest(string baseUrl)
        {
            Assert.That(new IntelligenceConnection { ModelId = "m", BaseUrl = baseUrl }.Problem(), Is.Null);
        }

        [TestCase("claude-sonnet-5-5", true)]
        [TestCase(" gemma3:27b ", true)]
        [TestCase("", false)]
        [TestCase("   ", false)]
        [TestCase(null, false)]
        [TestCase("two words", false)]
        [TestCase("line\nbreak", false)]
        public void AModelNameIsOneBoundedTokenTest(string? model, bool valid)
        {
            Assert.That(IntelligenceModelId.IsValid(model), Is.EqualTo(valid));
        }

        [Test]
        public void ATooLongModelNameIsNotValidTest()
        {
            Assert.That(IntelligenceModelId.IsValid(new string('m', IntelligenceModelId.MAXIMUM_LENGTH + 1)), Is.False);
        }

        #endregion

        #region Key And Failure Tests

        [Test]
        public async Task AFixedKeySourceGivesItsKeyAndNeverShowsItTest()
        {
            var source = new IntelligenceKeySourceFixed("secret-key-not-real");
            var key = await source.GetKeyAsync();
            var none = await IntelligenceKeySourceFixed.NONE.GetKeyAsync();
            Assert.Multiple(() =>
            {
                Assert.That(key, Is.EqualTo("secret-key-not-real"));
                Assert.That(source.ToString(), Does.Not.Contain("secret"));
                Assert.That(none, Is.Null);
            });
        }

        [Test]
        public void FailuresCarryTheirLabelCategoryAndStatusOnlyTest()
        {
            var transport = new IntelligenceTransportException("planning", IntelligenceTransportErrorCode.Throttled, 429);
            var envelope = new IntelligenceEnvelopeException("evaluation");
            Assert.Multiple(() =>
            {
                Assert.That((transport.Label, transport.Code, transport.StatusCode), Is.EqualTo(("planning", IntelligenceTransportErrorCode.Throttled, (int?)429)));
                Assert.That(envelope.Label, Is.EqualTo("evaluation"));
                Assert.Throws<ArgumentOutOfRangeException>(() => _ = new IntelligenceTransportException(null, (IntelligenceTransportErrorCode)99));
            });
        }

        #endregion
    }
}
