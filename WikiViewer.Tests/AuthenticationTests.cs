using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using Xunit;

namespace WikiViewer.Tests;

public class AuthenticationTests
{
    private sealed class FakeApiWorker : IApiWorker
    {
        private readonly Func<string, Dictionary<string, string>, string> _postHandler;
        public bool IsInitialized { get; private set; }
        public bool IsDisposed { get; private set; }
        public WikiInstance WikiContext { get; set; }
        public List<Dictionary<string, string>> PostedForms { get; } = new();
        public int TokenRequests { get; private set; }
        public IApiWorker CopiedFrom { get; private set; }

        public FakeApiWorker(Func<string, Dictionary<string, string>, string> postHandler)
        {
            _postHandler = postHandler;
        }

        public Task InitializeAsync(string baseUrl)
        {
            IsInitialized = true;
            return Task.CompletedTask;
        }

        public Task<string> GetJsonFromApiAsync(string url)
        {
            if (url.Contains("type=login"))
            {
                TokenRequests++;
                return Task.FromResult("{\"query\":{\"tokens\":{\"logintoken\":\"test-login-token+\\\\\"}}}");
            }
            return Task.FromResult("{\"query\":{\"watchlistraw\":[]}}");
        }

        public Task<string> PostAndGetJsonFromApiAsync(string url, Dictionary<string, string> postData)
        {
            PostedForms.Add(new Dictionary<string, string>(postData));
            return Task.FromResult(_postHandler(url, postData));
        }

        public Task<string> GetRawHtmlFromUrlAsync(string url) => Task.FromResult(string.Empty);
        public Task<byte[]> GetRawBytesFromUrlAsync(string url) => Task.FromResult(Array.Empty<byte>());
        public Task CopyApiCookiesFromAsync(IApiWorker source)
        {
            CopiedFrom = source;
            return Task.CompletedTask;
        }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeWorkerFactory : IApiWorkerFactory
    {
        private readonly Queue<FakeApiWorker> _workers;
        public FakeWorkerFactory(params FakeApiWorker[] workers) => _workers = new Queue<FakeApiWorker>(workers);
        public IApiWorker CreateApiWorker(WikiInstance wiki) => _workers.Dequeue();
        public Task<IApiWorker> CreateApiWorkerAsync(WikiInstance wiki) => Task.FromResult(CreateApiWorker(wiki));
    }

    [Fact]
    public async Task LoginAsync_WhenUiRequired_PreservesSessionWorkerForContinueLogin()
    {
        var wiki = new WikiInstance { Name = "TestWiki", BaseUrl = "https://example.org" };
        var account = new Account { Username = "Alice", WikiInstanceId = wiki.Id };
        var loginWorker = new FakeApiWorker((url, data) =>
        {
            if (!data.ContainsKey("logincontinue"))
            {
                return "{\"clientlogin\":{\"status\":\"UI\",\"requests\":[{\"id\":\"MediaWiki\\\\Extension\\\\OATHAuth\\\\Auth\\\\TOTPAuthenticationRequest\",\"fields\":{\"OATHToken\":{\"type\":\"string\",\"label\":\"Two-factor authentication code\",\"help\":\"Enter code\"}}}]}}";
            }

            Assert.Equal("1", data["logincontinue"]);
            Assert.Equal("123456", data["OATHToken"]);
            return "{\"clientlogin\":{\"status\":\"FAIL\",\"message\":\"Invalid token\"}}";
        });

        var auth = new AuthenticationService(account, wiki, new FakeWorkerFactory(loginWorker));

        var uiEx = await Assert.ThrowsAsync<AuthUiRequiredException>(() => auth.LoginAsync("secret"));
        Assert.Equal("UI", uiEx.LoginResult.status);
        Assert.False(loginWorker.IsDisposed);

        var failEx = await Assert.ThrowsAsync<Exception>(() => auth.ContinueLoginAsync(new Dictionary<string, string> { { "OATHToken", "123456" } }));
        Assert.Equal("Invalid token", failEx.Message);
        Assert.True(loginWorker.IsDisposed);
        Assert.Equal(2, loginWorker.PostedForms.Count);
    }

    [Fact]
    public async Task CancelPendingLogin_DisposesPreservedWorker()
    {
        var wiki = new WikiInstance { Name = "TestWiki", BaseUrl = "https://example.org" };
        var account = new Account { Username = "Alice", WikiInstanceId = wiki.Id };
        var loginWorker = new FakeApiWorker((_, _) => "{\"clientlogin\":{\"status\":\"UI\",\"requests\":[]}}");
        var auth = new AuthenticationService(account, wiki, new FakeWorkerFactory(loginWorker));

        await Assert.ThrowsAsync<AuthUiRequiredException>(() => auth.LoginAsync("secret"));
        Assert.False(loginWorker.IsDisposed);

        auth.CancelPendingLogin();
        Assert.True(loginWorker.IsDisposed);
    }
}
