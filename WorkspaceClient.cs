using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage.Streams;
namespace Coneale.Tasks;

internal sealed record Connection(string Server, string Token)
{
    public static Connection Parse(string server, string token)
    {
        if (!Uri.TryCreate(server.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Enter the HTTPS workspace origin, without a path.");
        if (!Regex.IsMatch(token.Trim(), @"\Act_[A-Za-z0-9_-]{43}\z")) throw new ArgumentException("Invalid device key.");
        return new(uri.GetLeftPart(UriPartial.Authority), token.Trim());
    }
}
internal static class DeviceStorage
{
    private static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Coneale","Tasks","connection.bin");
    public static async Task Save(Connection connection)
    {
        var provider=new DataProtectionProvider("LOCAL=user");
        var data=await provider.ProtectAsync(CryptographicBuffer.ConvertStringToBinary(JsonSerializer.Serialize(connection),BinaryStringEncoding.Utf8));
        CryptographicBuffer.CopyToByteArray(data,out var bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        await File.WriteAllBytesAsync(FileName+".tmp",bytes); File.Move(FileName+".tmp",FileName,true);
    }
    public static async Task<Connection?> Load()
    {
        try { var encrypted=CryptographicBuffer.CreateFromByteArray(await File.ReadAllBytesAsync(FileName));
            var data=await new DataProtectionProvider().UnprotectAsync(encrypted);
            var c=JsonSerializer.Deserialize<Connection>(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8,data));
            return c==null?null:Connection.Parse(c.Server,c.Token);
        } catch { return null; }
    }
    public static void Clear(){if(File.Exists(FileName))File.Delete(FileName);}
}
internal sealed class WorkspaceClient : IDisposable
{
    public Connection Connection { get; }
    private readonly HttpClient http;
    public WorkspaceClient(Connection connection)
    {
        Connection=connection;
        http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(connection.Server),Timeout=TimeSpan.FromSeconds(120)};
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",connection.Token);
        http.DefaultRequestHeaders.Add("X-Coneale-Client","windows");
    }
    public async Task<JsonNode?> Request(string path,HttpMethod? method=null,JsonNode? body=null)
    {
        if(!path.StartsWith("/api/")||path.Contains(".."))throw new ArgumentException("Invalid workspace route.");
        using var request=new HttpRequestMessage(method??HttpMethod.Get,path);
        if(body!=null)request.Content=JsonContent.Create(body);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead);
        if(!response.IsSuccessStatusCode)throw new HttpRequestException($"Workspace request failed ({(int)response.StatusCode}).",null,response.StatusCode);
        if((int)response.StatusCode==204)return null;
        await using var input=await response.Content.ReadAsStreamAsync();
        using var buffer=new MemoryStream();
        byte[] chunk=new byte[8192];int n;
        while((n=await input.ReadAsync(chunk))>0){if(buffer.Length+n>8*1024*1024)throw new InvalidDataException("Response exceeds limit.");buffer.Write(chunk,0,n);}
        buffer.Position=0;return await JsonNode.ParseAsync(buffer);
    }
    public async Task<List<JsonObject>> Tasks()
    {
        List<JsonObject> tasks=[];
        for(int offset=0;offset<=100000;offset+=200)
        {
            var page=(await Request($"/api/tasks?limit=200&offset={offset}"))!.AsArray();
            tasks.AddRange(page.OfType<JsonObject>());
            if(page.Count<200)return tasks;
        }
        throw new InvalidDataException("Task limit exceeded.");
    }
    public void Dispose()=>http.Dispose();
}
