using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;
using Newtonsoft.Json;

namespace GuIltyAccountManager.Services
{
    public class LocalServerService
    {
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;

        public Func<List<RobloxAccount>>? GetAccounts { get; set; }
        public Func<string, RobloxAccount?>? FindAccount { get; set; }
        public Func<string, long, string?, Task>? LaunchAccount { get; set; }
        public AppSettings? Settings { get; set; }

        public void Start(int port, string token)
        {
            Stop();
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            Task.Run(() => ListenLoop(_cts.Token, token));
        }

        public void Stop()
        {
            _cts?.Cancel();
            _listener?.Stop();
            _listener = null;
        }

        private async Task ListenLoop(CancellationToken ct, string token)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(ctx, token));
                }
                catch { break; }
            }
        }

        private async Task HandleRequest(HttpListenerContext ctx, string token)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            res.ContentType = "application/json";
            res.Headers.Add("Access-Control-Allow-Origin", "http://127.0.0.1");

            // Token auth on every request
            string? reqToken = req.QueryString["token"];
            if (reqToken != token)
            {
                await WriteResponse(res, 401, "{\"error\":\"unauthorized\"}");
                return;
            }

            string path = req.Url?.AbsolutePath.TrimEnd('/').ToLower() ?? "";
            string? username = req.QueryString["username"];

            switch (path)
            {
                case "/getaccounts":
                    if (Settings?.GetAccountsEnabled != true) { await WriteResponse(res, 403, "{\"error\":\"disabled\"}"); return; }
                    var accounts = GetAccounts?.Invoke() ?? new List<RobloxAccount>();
                    var names = accounts.ConvertAll(a => a.Alias.Length > 0 ? a.Alias : a.Username);
                    await WriteResponse(res, 200, JsonConvert.SerializeObject(names));
                    break;

                case "/getcookie":
                    if (Settings?.GetCookieEnabled != true) { await WriteResponse(res, 403, "{\"error\":\"disabled\"}"); return; }
                    if (string.IsNullOrEmpty(username)) { await WriteResponse(res, 400, "{\"error\":\"missing username\"}"); return; }
                    var acct = FindAccount?.Invoke(username);
                    if (acct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    string cookie = EncryptionService.Decrypt(acct.EncryptedCookie);
                    await WriteResponse(res, 200, JsonConvert.SerializeObject(new { cookie }));
                    break;

                case "/launchaccount":
                    if (string.IsNullOrEmpty(username)) { await WriteResponse(res, 400, "{\"error\":\"missing username\"}"); return; }
                    string? placeIdStr = req.QueryString["placeid"];
                    string? serverId = req.QueryString["serverid"];
                    if (!long.TryParse(placeIdStr, out long placeId)) { await WriteResponse(res, 400, "{\"error\":\"invalid placeid\"}"); return; }
                    var launchAcct = FindAccount?.Invoke(username);
                    if (launchAcct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    string launchCookie = EncryptionService.Decrypt(launchAcct.EncryptedCookie);
                    if (LaunchAccount != null) await LaunchAccount(launchCookie, placeId, serverId);
                    await WriteResponse(res, 200, "{\"success\":true}");
                    break;

                case "/getfield":
                    if (string.IsNullOrEmpty(username)) { await WriteResponse(res, 400, "{\"error\":\"missing username\"}"); return; }
                    string? fieldKey = req.QueryString["field"];
                    var fieldAcct = FindAccount?.Invoke(username);
                    if (fieldAcct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    string fieldVal = fieldAcct.CustomFields.TryGetValue(fieldKey ?? "", out string? fv) ? fv : "";
                    await WriteResponse(res, 200, JsonConvert.SerializeObject(new { value = fieldVal }));
                    break;

                case "/setfield":
                    if (string.IsNullOrEmpty(username)) { await WriteResponse(res, 400, "{\"error\":\"missing username\"}"); return; }
                    string? setKey = req.QueryString["field"];
                    string? setVal = req.QueryString["value"];
                    var setAcct = FindAccount?.Invoke(username);
                    if (setAcct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    if (!string.IsNullOrEmpty(setKey)) setAcct.CustomFields[setKey] = setVal ?? "";
                    await WriteResponse(res, 200, "{\"success\":true}");
                    break;

                case "/getalias":
                    var aliasAcct = FindAccount?.Invoke(username ?? "");
                    if (aliasAcct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    await WriteResponse(res, 200, JsonConvert.SerializeObject(new { alias = aliasAcct.Alias }));
                    break;

                case "/setalias":
                    string body = await new StreamReader(req.InputStream).ReadToEndAsync();
                    var aliasData = JsonConvert.DeserializeObject<dynamic>(body);
                    var setAliasAcct = FindAccount?.Invoke((string?)aliasData?.username ?? "");
                    if (setAliasAcct == null) { await WriteResponse(res, 404, "{\"error\":\"not found\"}"); return; }
                    setAliasAcct.Alias = (string?)aliasData?.alias ?? "";
                    await WriteResponse(res, 200, "{\"success\":true}");
                    break;

                default:
                    await WriteResponse(res, 404, "{\"error\":\"unknown endpoint\"}");
                    break;
            }
        }

        private static async Task WriteResponse(HttpListenerResponse res, int status, string json)
        {
            res.StatusCode = status;
            byte[] buf = Encoding.UTF8.GetBytes(json);
            res.ContentLength64 = buf.Length;
            await res.OutputStream.WriteAsync(buf);
            res.OutputStream.Close();
        }
    }
}
