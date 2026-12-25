using Cysharp.Threading.Tasks;
#if !GODOT_SYSTEM_HTTP
using MajdataPlay.Net.Curl;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if GODOT
using Button = Godot.BaseButton;
using Debug = Godot.GD;
using Text = MajdataPlay.GodotPlayer.SceneText;
#else
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Other
{
#if GODOT
    /// <summary>Runs the source request batches on the converted Godot scene.</summary>
    internal sealed class MultiHttpTest
    {
        /// <summary>The serialized address that receives every request.</summary>
        private readonly string testUrl;

        /// <summary>The number of simultaneous requests in a batch.</summary>
        private readonly int concurrentRequests;

        /// <summary>The HTTP method of each request.</summary>
        private readonly string method;

        /// <summary>The optional text content of each request.</summary>
        private readonly string payload;

        /// <summary>The label that receives the log.</summary>
        private readonly Text? logText;

        /// <summary>The button that starts the curl batch.</summary>
        private readonly Button? curlButton;

        /// <summary>The button that starts the HttpClient batch.</summary>
        private readonly Button? httpClientButton;
#else
    public class MultiHttpTest : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private string testUrl = "https://httpbin.org/get";
        [SerializeField, Min(1)] private int concurrentRequests = 20;
        [SerializeField] string method = "GET";
        [SerializeField] string payload = "";

        [Header("UI")]
        [SerializeField] private Text? logText;
        [SerializeField] private Button? curlButton;
        [SerializeField] private Button? httpClientButton;
        [SerializeField] private Button? unityWebRequestButton;
#endif

        // Curl client and HttpClient instances
        private HttpClient _curl = null!;
        private HttpClient _httpClient = null!;

        // Logging and cancellation
        private StringBuilder _log = new();
        private CancellationTokenSource _cts = null!;

#if GODOT
        /// <summary>Binds the settings and controls of the converted scene.</summary>
        /// <param name="scene">The scene that holds the serialized request settings.</param>
        /// <param name="log">The label that receives the log.</param>
        /// <param name="curl">The button that starts the curl batch.</param>
        /// <param name="httpClient">The button that starts the HttpClient batch.</param>
        internal MultiHttpTest(GodotPlayer.SampleScene scene, Text log, Button curl, Button httpClient)
        {
            testUrl = scene.TestUrl;
            concurrentRequests = scene.ConcurrentRequests;
            method = scene.Method;
            payload = scene.Payload;
            logText = log;
            curlButton = curl;
            httpClientButton = httpClient;
        }

        /// <summary>Creates both clients and connects the buttons to their batches.</summary>
        internal void Start()
#else
        void Start()
#endif
        {
#if GODOT_SYSTEM_HTTP
            var curlHandler = new HttpClientHandler
#else
            var curlHandler = new CurlHttpMessageHandler
#endif
            {
                MaxConnectionsPerServer = 64
            };
            _httpClient = MajEnv.CreateHttpClient(new HttpClientHandler(), useGameTimeout: false);
            _curl = MajEnv.CreateHttpClient(curlHandler, useGameTimeout: false);

#if GODOT
            if (curlButton != null)
            {
                curlButton.Pressed += () => RunCurlBatch().Forget();
            }
            if (httpClientButton != null)
            {
                httpClientButton.Pressed += () => RunHttpClientBatch().Forget();
            }
#else
            if (curlButton != null)
                curlButton.onClick.AddListener(() => RunCurlBatch().Forget());
            if (httpClientButton != null)
                httpClientButton.onClick.AddListener(() => RunHttpClientBatch().Forget());
            if (unityWebRequestButton != null)
                unityWebRequestButton.onClick.AddListener(() => RunUnityWebRequestBatch().Forget());
#endif
        }

#if GODOT
        /// <summary>Cancels the running batch and releases both clients.</summary>
        internal void OnDestroy()
#else
        void OnDestroy()
#endif
        {
            _httpClient?.Dispose();
            _curl?.Dispose();
            _cts?.Cancel();
            _cts?.Dispose();
        }

        void ResetLog()
        {
            _log.Clear();
            if (logText != null) logText.text = string.Empty;
        }

        void Log(string msg)
        {
#if GODOT
            Debug.Print(msg);
#else
            Debug.Log(msg);
#endif
            _log.AppendLine(msg);
            if (logText != null) logText.text = _log.ToString();
        }

        void CancelRunning()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            ResetLog();
        }

        // ---------- Curl ----------
        async UniTask RunCurlBatch()
        {
            CancelRunning();
            var ct = _cts.Token;
            var start = DateTime.UtcNow;

            var tasks = new UniTask[concurrentRequests];
            for (int i = 0; i < concurrentRequests; i++)
            {
                int idx = i;
                tasks[i] = PerformCurlAsync(testUrl, idx, method, payload, ct);
            }

            try
            {
                await UniTask.WhenAll(tasks);
                var totalMs = (DateTime.UtcNow - start).TotalMilliseconds;
                Log($"[Curl] Total: {totalMs:F1} ms, Avg: {totalMs / concurrentRequests:F1} ms");
            }
            catch (OperationCanceledException)
            {
                Log("[Curl] Canceled");
            }
            catch (Exception ex)
            {
                Log($"[Curl] Exception: {ex.GetType().Name}: {ex.Message}");
            }
        }

        async UniTask PerformCurlAsync(string url, int index, string method, string payload, CancellationToken ct)
        {
            try
            {
                var httpMethod = new HttpMethod(method);
                var httpPayload = default(HttpContent?);
                if (!string.IsNullOrEmpty(payload))
                {
                    httpPayload = new StringContent(payload);
                }
                var httpMessage = new HttpRequestMessage(httpMethod, url)
                {
                    Content = httpPayload
                };
                using var resp = await _curl.SendAsync(httpMessage, ct);
                bool success = resp.StatusCode is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices;
                var body = await resp.Content.ReadAsByteArrayAsync() ?? Array.Empty<byte>();
                int length = body.Length;
                string sha256 = ComputeSha256Hex(body);
                Log($"[Curl] #{index} {(success ? "SUCCESS" : "FAIL")} ({resp.StatusCode}) BodyLen={length} SHA256={sha256}");
            }
            catch (OperationCanceledException)
            {
                // propagate to caller
                throw;
            }
            catch (Exception ex)
            {
                Log($"[Curl] #{index} FAIL ({ex.GetType().Name})");
            }
        }

        // ---------- HttpClient ----------
        async UniTask RunHttpClientBatch()
        {
            CancelRunning();
            var ct = _cts.Token;
            var start = DateTime.UtcNow;

            var tasks = new UniTask[concurrentRequests];
            for (int i = 0; i < concurrentRequests; i++)
            {
                int idx = i;
                tasks[i] = PerformHttpClientAsync(testUrl, idx, method, payload, ct);
            }

            try
            {
                await UniTask.WhenAll(tasks);
                var totalMs = (DateTime.UtcNow - start).TotalMilliseconds;
                Log($"[HttpClient] Total: {totalMs:F1} ms, Avg: {totalMs / concurrentRequests:F1} ms");
            }
            catch (OperationCanceledException)
            {
                Log("[HttpClient] Canceled");
            }
            catch (Exception ex)
            {
                Log($"[HttpClient] Exception: {ex.GetType().Name}: {ex.Message}");
            }
        }

        async UniTask PerformHttpClientAsync(string url, int index, string method, string payload, CancellationToken ct)
        {
            try
            {
                var httpMethod = new HttpMethod(method);
                var httpPayload = default(HttpContent?);
                if (!string.IsNullOrEmpty(payload))
                {
                    httpPayload = new StringContent(payload);
                }
                var httpMessage = new HttpRequestMessage(httpMethod, url)
                {
                    Content = httpPayload
                };
                using var resp = await _httpClient.SendAsync(httpMessage, ct);
                bool success = resp.IsSuccessStatusCode;

                // 读取 body bytes
                byte[] bodyBytes = Array.Empty<byte>();
                try
                {
                    // ReadAsByteArrayAsync 没有 cancellation token 在某些框架版本中，
                    // 这里先读取完整内容（通常足够用于测试）。若需严格支持 ct，可改用 ReadAsStreamAsync 并手动读取。
                    bodyBytes = await resp.Content.ReadAsByteArrayAsync();
                }
                catch
                {
                    // 忽略读取错误，bodyBytes 保持为空
                }

                int length = bodyBytes?.Length ?? 0;
                string sha256 = ComputeSha256Hex(bodyBytes);
                Log($"[HttpClient] #{index} {(success ? "SUCCESS" : "FAIL")} ({(int)resp.StatusCode}) BodyLen={length} SHA256={sha256}");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log($"[HttpClient] #{index} FAIL ({ex.GetType().Name})");
            }
        }

#if !GODOT
        // ---------- UnityWebRequest ----------
        async UniTask RunUnityWebRequestBatch()
        {
            CancelRunning();
            var ct = _cts.Token;
            var start = DateTime.UtcNow;

            var tasks = new UniTask[concurrentRequests];
            for (int i = 0; i < concurrentRequests; i++)
            {
                int idx = i;
                tasks[i] = PerformUnityWebRequestAsync(testUrl, idx, method, payload, ct);
            }

            try
            {
                await UniTask.WhenAll(tasks);
                var totalMs = (DateTime.UtcNow - start).TotalMilliseconds;
                Log($"[UnityWebRequest] Total: {totalMs:F1} ms, Avg: {totalMs / concurrentRequests:F1} ms");
            }
            catch (OperationCanceledException)
            {
                Log("[UnityWebRequest] Canceled");
            }
            catch (Exception ex)
            {
                Log($"[UnityWebRequest] Exception: {ex.GetType().Name}: {ex.Message}");
            }
        }

        async UniTask PerformUnityWebRequestAsync(string url, int index, string method, string payload, CancellationToken ct)
        {
            using var req = UnityWebRequest.Get(url);
            try
            {
                await req.SendWebRequest().WithCancellation(ct);

#if UNITY_2020_2_OR_NEWER
                bool success = req.result == UnityWebRequest.Result.Success;
#else
                bool success = !(req.isNetworkError || req.isHttpError);
#endif
                byte[] data = req.downloadHandler != null ? req.downloadHandler.data ?? Array.Empty<byte>() : Array.Empty<byte>();
                int length = data.Length;
                string sha256 = ComputeSha256Hex(data);
                Log($"[UnityWebRequest] #{index} {(success ? "SUCCESS" : "FAIL")} ({req.responseCode}) BodyLen={length} SHA256={sha256}");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log($"[UnityWebRequest] #{index} FAIL ({ex.GetType().Name})");
            }
        }

#endif
        // ---------- Helpers ----------
        private static string ComputeSha256Hex(byte[]? data)
        {
            if (data == null || data.Length == 0)
                return "0".PadLeft(64, '0'); // 空 body 的 sha256 表示为 64 个 0（可按需修改）

            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(data);
            // 转为小写 hex
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2"));
            return sb.ToString();

        }
    }
}
