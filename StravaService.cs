using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SuitoRide;

internal sealed record StravaCredentials(string ClientId,string ClientSecret,string AccessToken,string RefreshToken,long ExpiresAt,long AthleteId);
internal sealed record StravaReceipt(string State,long? UploadId=null,long? ActivityId=null);

internal enum StravaUploadState { Disconnected, NotSent, Sending, Pending, Failed, Unknown, Sent, Linked }

internal sealed record StravaUploadStatus(StravaUploadState State, long? ActivityId = null);

internal sealed class StravaService
{
    readonly string folder;
    readonly HttpClient http;
    readonly Action<string> openBrowser;
    readonly SemaphoreSlim operation=new(1,1);
    volatile Tuple<long, Guid>? activeUpload;
    public event Action<Guid>? UploadStatusChanged;
    public StravaService(string? dataFolder=null,HttpClient? client=null,Action<string>? browser=null)
    {
        folder=dataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuitoRide","strava");
        http=client ?? new HttpClient { Timeout=TimeSpan.FromSeconds(30) };
        openBrowser=browser ?? (url=>{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});});
    }
    string AuthPath=>Path.Combine(folder,"authorization.dat");
    public bool IsConnected=>File.Exists(AuthPath);
    string AutoUploadPath => Path.Combine(folder, "auto-upload.txt");

    public bool AutoUploadEnabled => AutoUploadAthlete() is long athlete && TryReadAthlete() == athlete;

    long? AutoUploadAthlete()
    {
        try
        {
            if (File.Exists(AutoUploadPath) &&
                long.TryParse(File.ReadAllText(AutoUploadPath), System.Globalization.CultureInfo.InvariantCulture, out long athlete) && athlete > 0)
                return athlete;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    internal long? TryReadAthlete()
    {
        try { return IsConnected ? LoadCredentials().AthleteId : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidOperationException)
        { return null; }
    }

    public void SetAutoUpload(bool enabled)
    {
        if (enabled)
        {
            var athlete = LoadCredentials().AthleteId;
            WriteAtomic(AutoUploadPath, Encoding.UTF8.GetBytes(athlete.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        else if (File.Exists(AutoUploadPath)) File.Delete(AutoUploadPath);
    }

    internal static bool IsAutomaticCandidate(RideRecord ride)
    {
        if (ride.Result is not ("Dokončeno" or "Ukončeno")) return false;
        return ride.IsFtpTest || ride.Ftp != null ? ride.Ftp != null : ride.Result == "Dokončeno";
    }
    static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    void WriteAtomic(string path,byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temp,bytes);File.Move(temp,path,true); }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    void SaveCredentials(StravaCredentials auth)
    {
        byte[] plain=JsonSerializer.SerializeToUtf8Bytes(auth);
        try{WriteAtomic(AuthPath,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    StravaCredentials LoadCredentials()
    {
        if(!File.Exists(AuthPath))throw new InvalidOperationException(UiText.Get("Nejprve propoj účet Strava."));
        byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(AuthPath),null,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<StravaCredentials>(plain,JsonOptions) ?? throw new InvalidDataException(UiText.Get("Uložené přihlášení je neplatné."));}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    public async Task ForgetAsync()
    {
        SetAutoUpload(false);
        await operation.WaitAsync();
        try { if (File.Exists(AuthPath)) File.Delete(AuthPath); }
        finally { operation.Release(); }
    }
    static int FreePort()
    {
        var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();
        try{return ((IPEndPoint)socket.LocalEndpoint).Port;}finally{socket.Stop();}
    }
    public async Task ConnectAsync(string clientId,string secret,CancellationToken token)
    {
        await operation.WaitAsync(token);
        try { await ConnectCoreAsync(clientId, secret, token); }
        finally { operation.Release(); }
    }

    async Task ConnectCoreAsync(string clientId,string secret,CancellationToken token)
    {
        clientId=clientId.Trim();secret=secret.Trim();
        if(!long.TryParse(clientId,out long id)||id<=0 || string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException(UiText.Get("Zadej platné Client ID a Client Secret ze Stravy."));
        string state=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        int port=FreePort();string callback=$"http://127.0.0.1:{port}/callback/";
        using var listener=new HttpListener();
        listener.Prefixes.Add(callback);listener.Start();
        string auth="https://www.strava.com/oauth/authorize?"+
            $"client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(callback)}"+
            $"&response_type=code&approval_prompt=auto&scope={Uri.EscapeDataString("activity:write")}&state={state}";
        openBrowser(auth);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        while(true)
        {
            var context=await listener.GetContextAsync().WaitAsync(timeout.Token);
            var query=context.Request.QueryString;
            bool valid=string.Equals(query["state"],state,StringComparison.Ordinal);
            string? code=query["code"],scope=query["scope"],error=query["error"];
            string response=valid ? UiText.Get("Odpověď byla přijata. Vrať se do aplikace Suito Ride.") : UiText.Get("Neplatná odpověď. Vrať se do aplikace.");
            byte[] body=Encoding.UTF8.GetBytes(response);
            context.Response.StatusCode=valid?200:400;context.Response.ContentType="text/plain; charset=utf-8";
            context.Response.ContentLength64=body.Length;
            try{await context.Response.OutputStream.WriteAsync(body,timeout.Token);}finally{context.Response.Close();}
            if(!valid)continue;
            if(error!=null)throw new InvalidOperationException(UiText.Get("Přístup ke Stravě nebyl povolen."));
            if(string.IsNullOrEmpty(code) || !(scope??"").Split(',', ' ').Contains("activity:write"))
                throw new InvalidOperationException(UiText.Get("Strava neudělila oprávnění k zápisu aktivit."));
            using var form=new FormUrlEncodedContent(new Dictionary<string,string>{
                ["client_id"]=clientId,["client_secret"]=secret,["code"]=code,["grant_type"]="authorization_code"});
            using var result=await http.PostAsync("https://www.strava.com/oauth/token",form,timeout.Token);
            if(!result.IsSuccessStatusCode)throw new InvalidOperationException(UiText.Format($"Strava nepřijala propojení (HTTP {(int)result.StatusCode})."));
            using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync(timeout.Token));
            var root=json.RootElement;
            long athlete=root.GetProperty("athlete").GetProperty("id").GetInt64();
            var credentials=new StravaCredentials(clientId,secret,root.GetProperty("access_token").GetString()!,
                root.GetProperty("refresh_token").GetString()!,root.GetProperty("expires_at").GetInt64(),athlete);
            if (AutoUploadAthlete() is long automaticAthlete && automaticAthlete != athlete)
                SetAutoUpload(false);
            SaveCredentials(credentials);
            return;
        }
    }
    async Task<StravaCredentials> ValidCredentials(StravaCredentials auth, CancellationToken token)
    {
        if(auth.ExpiresAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300)return auth;
        using var form=new FormUrlEncodedContent(new Dictionary<string,string>{
            ["client_id"]=auth.ClientId,["client_secret"]=auth.ClientSecret,
            ["refresh_token"]=auth.RefreshToken,["grant_type"]="refresh_token"});
        using var result=await http.PostAsync("https://www.strava.com/oauth/token",form,token);
        if(!result.IsSuccessStatusCode)throw new InvalidOperationException(UiText.Format($"Strava neobnovila přístup (HTTP {(int)result.StatusCode}). Zkus účet znovu propojit."));
        using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync(token));var root=json.RootElement;
        auth=auth with{AccessToken=root.GetProperty("access_token").GetString()!,RefreshToken=root.GetProperty("refresh_token").GetString()!,ExpiresAt=root.GetProperty("expires_at").GetInt64()};
        SaveCredentials(auth);
        return auth;
    }
    string ReceiptPath(long athlete,Guid ride)=>Path.Combine(folder,$"{athlete}-{ride:N}.json");
    StravaReceipt? GetReceipt(long athlete,Guid ride)
    {
        string path=ReceiptPath(athlete,ride);
        return File.Exists(path)?JsonSerializer.Deserialize<StravaReceipt>(File.ReadAllText(path),JsonOptions):null;
    }
    void SetReceipt(long athlete,Guid ride,StravaReceipt receipt)=>WriteAtomic(ReceiptPath(athlete,ride),JsonSerializer.SerializeToUtf8Bytes(receipt));
    string ActivityLinkPath(Guid ride) => Path.Combine(folder, $"link-{ride:N}.txt");

    public long? GetActivityLink(Guid ride)
    {
        var path = ActivityLinkPath(ride);
        return File.Exists(path) && TryParseActivityId(File.ReadAllText(path), out long id) ? id : null;
    }

    public async Task SetActivityLinkAsync(Guid ride, long? activity)
    {
        if (activity is <= 0) throw new ArgumentOutOfRangeException(nameof(activity));
        await operation.WaitAsync();
        try
        {
            var path = ActivityLinkPath(ride);
            if (activity is long id)
                WriteAtomic(path, Encoding.UTF8.GetBytes(id.ToString(CultureInfo.InvariantCulture)));
            else
                File.Delete(path);
            UploadStatusChanged?.Invoke(ride);
        }
        finally { operation.Release(); }
    }

    internal static bool TryParseActivityId(string text, out long activity)
    {
        text = text.Trim();
        const string prefix = "/activities/";
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            uri.Host is ("strava.com" or "www.strava.com") &&
            uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
            text = uri.AbsolutePath[prefix.Length..].TrimEnd('/');

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out activity) && activity > 0;
    }

    public StravaUploadStatus GetUploadStatus(long? athlete, Guid ride)
    {
        try
        {
            if (GetActivityLink(ride) is long linked) return new(StravaUploadState.Linked, linked);
            if (athlete is not long id) return new(StravaUploadState.Disconnected);
            var receipt = GetReceipt(id, ride);
            if (receipt?.ActivityId is > 0) return new(StravaUploadState.Sent, receipt.ActivityId);
            if (activeUpload is { } active && active.Item1 == id && active.Item2 == ride)
                return new(StravaUploadState.Sending);
            return new(receipt?.State switch
            {
                null => StravaUploadState.NotSent,
                "pending" => StravaUploadState.Pending,
                "failed" => StravaUploadState.Failed,
                _ => StravaUploadState.Unknown
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable receipt could be the only local evidence of an upload.
            return new(StravaUploadState.Unknown);
        }
    }

    public async Task<long> SendAsync(RideRecord ride, string name, string? description, CancellationToken token)
    {
        await operation.WaitAsync(token);
        try
        {
            if (GetActivityLink(ride.Id) != null)
                throw new InvalidOperationException(UiText.Get("Odkaz na aktivitu je uložený."));
            return (await UploadAsync(ride, name, description, LoadCredentials(), token))!.Value;
        }
        finally { operation.Release(); }
    }

    public async Task<long?> TrySendAutomaticallyAsync(RideRecord ride, CancellationToken token)
    {
        if (!IsAutomaticCandidate(ride)) return null;
        await operation.WaitAsync(token);
        try
        {
            if (AutoUploadAthlete() is not long athlete || TryReadAthlete() != athlete || GetActivityLink(ride.Id) != null)
                return null;
            var auth = LoadCredentials();
            var details = StravaActivityDetails.FromRide(ride);
            return await UploadAsync(ride, details.Name, details.Description, auth, token, automatic: true);
        }
        finally { operation.Release(); }
    }

    async Task<long?> UploadAsync(RideRecord ride, string name, string? description, StravaCredentials auth,
        CancellationToken token, bool automatic = false)
    {
        var athlete = auth.AthleteId;
        var receipt = GetReceipt(athlete, ride.Id);
        if (receipt?.ActivityId is > 0) return receipt.ActivityId;
        if (receipt != null && receipt.State is not ("pending" or "failed"))
            throw new InvalidOperationException(UiText.Get("Výsledek předchozího odeslání není známý. Nejdřív ověř aktivitu ve Stravě, aby nevznikla duplicita."));

        activeUpload = Tuple.Create(athlete, ride.Id);
        try
        {
            UploadStatusChanged?.Invoke(ride.Id);
            auth = await ValidCredentials(auth, token);
            if (automatic && AutoUploadAthlete() != auth.AthleteId) return null;
            return await SendCoreAsync(ride, name, description, auth, receipt, token);
        }
        catch
        {
            // Failures before submission can be retried. Preserve evidence of a submission.
            if (receipt == null && !File.Exists(ReceiptPath(athlete, ride.Id)))
                SetReceipt(athlete, ride.Id, new("failed"));
            throw;
        }
        finally
        {
            activeUpload = null;
            UploadStatusChanged?.Invoke(ride.Id);
        }
    }

    async Task<long> SendCoreAsync(RideRecord ride, string name, string? description,
        StravaCredentials auth, StravaReceipt? receipt, CancellationToken token)
    {
        long uploadId;
        if(receipt?.UploadId is long pending)uploadId=pending;
        else {
            byte[] fit = FitExporter.Create(ride);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(fit), "file", $"suitoride-{ride.Id:N}.fit");
            form.Add(new StringContent("fit"), "data_type");
            form.Add(new StringContent(name), "name");
            if (!string.IsNullOrWhiteSpace(description)) form.Add(new StringContent(description), "description");
            form.Add(new StringContent($"suitoride-{ride.Id:N}"),"external_id");
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://www.strava.com/api/v3/uploads");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",auth.AccessToken);
            request.Content=form;
            SetReceipt(auth.AthleteId,ride.Id,new("sending"));
            HttpResponseMessage result;
            try{result=await http.SendAsync(request,token);}
            catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException)
            {throw new InvalidOperationException(UiText.Get("Nepodařilo se ověřit výsledek odeslání. Nejdřív zkontroluj Stravu, než jízdu odešleš znovu."),ex);}
            using(result)
            {
                if(!result.IsSuccessStatusCode)
                {
                    if ((int)result.StatusCode is >= 400 and < 500 &&
                        result.StatusCode is not (HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout))
                        SetReceipt(auth.AthleteId, ride.Id, new("failed"));
                    throw new InvalidOperationException(UiText.Format($"Strava nahrání nepřijala (HTTP {(int)result.StatusCode})."));
                }
                using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync(token));
                uploadId=json.RootElement.GetProperty("id").GetInt64();
                SetReceipt(auth.AthleteId,ride.Id,new("pending",uploadId));
            }
        }
        for(int i=0;i<30;i++)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,$"https://www.strava.com/api/v3/uploads/{uploadId}");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",auth.AccessToken);
            using var response=await http.SendAsync(request,token);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException(UiText.Format($"Stav nahrávání nelze ověřit (HTTP {(int)response.StatusCode})."));
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root=json.RootElement;
            if(root.TryGetProperty("activity_id",out var a)&&a.ValueKind==JsonValueKind.Number)
            {
                long activity=a.GetInt64();SetReceipt(auth.AthleteId,ride.Id,new("complete",uploadId,activity));return activity;
            }
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String &&
                error.GetString() is { } message && !string.IsNullOrWhiteSpace(message))
            {
                // Strava can report a duplicate of an activity that was uploaded separately.
                var duplicate = Regex.Match(message, @"\bduplicate of activity ([0-9]+)\b", RegexOptions.IgnoreCase);
                if (long.TryParse(duplicate.Groups[1].Value, out long activity) && activity > 0)
                {
                    SetReceipt(auth.AthleteId, ride.Id, new("complete", uploadId, activity));
                    return activity;
                }
                SetReceipt(auth.AthleteId, ride.Id, new("failed"));
                throw new InvalidOperationException(UiText.Get("Strava aktivitu nezpracovala: ") + message);
            }
            await Task.Delay(1000,token);
        }
        throw new InvalidOperationException(UiText.Get("Strava jízdu ještě zpracovává. Stav můžeš ověřit opětovným stiskem tlačítka."));
    }
}
