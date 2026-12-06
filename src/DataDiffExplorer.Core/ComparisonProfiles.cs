using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

public sealed record FileEvidence(long Length, string Sha256);
public sealed record ProfileSource(string Path, bool Relative, DatasetFormat Format, TableReference Table, string Key,
    IReadOnlyList<ColumnSchema> Columns, FileEvidence Evidence);
public sealed record ComparisonProfile(int Version, string Policy, string Engine, ProfileSource Left, ProfileSource Right);
public sealed record LoadedComparisonProfile(ComparisonProfile Profile, string Location, string LeftPath, string RightPath);

/// <summary>Holds read leases until the caller finishes materializing a fresh comparison.</summary>
public sealed class PreparedProfileComparison : IAsyncDisposable
{
    private readonly FileStream leftLease, rightLease;
    public DatasetSchema Left { get; }
    public DatasetSchema Right { get; }
    public KeyMapping Keys { get; }
    public FileEvidence LeftEvidence { get; }
    public FileEvidence RightEvidence { get; }
    public bool LeftChanged { get; }
    public bool RightChanged { get; }
    internal PreparedProfileComparison(DatasetSchema left, DatasetSchema right, KeyMapping keys, FileEvidence a, FileEvidence b,
        bool leftChanged, bool rightChanged, FileStream leftLease, FileStream rightLease)
    {
        Left=left; Right=right; Keys=keys; LeftEvidence=a; RightEvidence=b; LeftChanged=leftChanged; RightChanged=rightChanged;
        this.leftLease=leftLease; this.rightLease=rightLease;
    }
    public async ValueTask DisposeAsync() { try { await rightLease.DisposeAsync(); } finally { if (!ReferenceEquals(leftLease,rightLease)) await leftLease.DisposeAsync(); } }
}

/// <summary>Explicit local configuration, no rows or automatic reopening; first profile contract is DuckDB-only.</summary>
public static class ComparisonProfiles
{
    public const int Version = 1;
    public const string Policy = "typed-exact-v2";
    public const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, WriteIndented=true, MaxDepth=16,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true, RespectNullableAnnotations=true,
        Converters={new JsonStringEnumConverter<DatasetFormat>(allowIntegerValues:false)}
    };

    public static async Task<LoadedComparisonProfile> SaveAsync(DatasetSchema left, DatasetSchema right, KeyMapping keys,
        string destination, bool relativePaths=true, CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var path=LocalJsonPath.NewFile(destination);
        if (File.Exists(path) || Directory.Exists(path)) throw new ArgumentException("El perfil de destino ya existe. Elige un archivo nuevo; no se sobrescribe.");
        await using var prepared=await OpenAsync(left.Source,right.Source,left.Columns,right.Columns,keys,null,null,false,token);
        ProfileSource Source(DatasetSchema schema, string key, FileEvidence evidence)
        {
            var stored=relativePaths ? Path.GetRelativePath(Path.GetDirectoryName(path)!,schema.Source.Path) : schema.Source.Path;
            return new(stored,!Path.IsPathFullyQualified(stored),DatasetFormat.DuckDb,schema.Source.Table,key,schema.Columns.ToArray(),evidence);
        }
        var engine=await Task.Run(EngineIdentity,token);
        var profile=new ComparisonProfile(Version,Policy,engine,Source(prepared.Left,keys.LeftColumn,prepared.LeftEvidence),Source(prepared.Right,keys.RightColumn,prepared.RightEvidence));
        var loaded=Resolve(profile,path);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(profile,JsonOptions);
        if (bytes.Length>MaxBytes) throw new NotSupportedException("El perfil supera 256 KiB de configuración; no se trunca.");
        var temporary=Path.Combine(Path.GetDirectoryName(path)!,".data-diff-profile-"+Guid.NewGuid().ToString("N")+".tmp");
        var created=false;
        try
        {
            await using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous))
            { created=true; await file.WriteAsync(bytes,token); await file.FlushAsync(token); }
            token.ThrowIfCancellationRequested(); LocalJsonPath.NewFile(path); File.Move(temporary,path,overwrite:false); created=false;
            return loaded;
        }
        finally { if(created) File.Delete(temporary); } // Only the exact random file this operation created.
    }

    public static async Task<LoadedComparisonProfile> LoadAsync(string location, CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var path=LocalDuckDbReader.ValidatePath(LocalJsonPath.Absolute(location));
        await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
        if(file.Length>MaxBytes) throw new NotSupportedException("El perfil supera 256 KiB; no se carga.");
        var bytes=new byte[checked((int)file.Length)]; await file.ReadExactlyAsync(bytes,token);
        try
        {
            using var json=JsonDocument.Parse(bytes,new(){MaxDepth=16});
            CheckDuplicates(json.RootElement);
            if(json.RootElement.ValueKind!=JsonValueKind.Object || !json.RootElement.TryGetProperty("version",out var version) ||
                version.ValueKind!=JsonValueKind.Number || !version.TryGetInt32(out var number)) throw new ArgumentException("Perfil sin versión válida.");
            if(number!=Version) throw new NotSupportedException("Versión de perfil no admitida; no se migra ni modifica automáticamente.");
            var profile=json.RootElement.Deserialize<ComparisonProfile>(JsonOptions) ?? throw new ArgumentException("Perfil vacío.");
            token.ThrowIfCancellationRequested(); return Resolve(profile,path); // Lexical paths only; no source is opened here.
        }
        catch(JsonException ex) { throw new ArgumentException("Perfil JSON no válido, incompleto o con campos no admitidos.",ex); }
    }

    public static async Task<PreparedProfileComparison> PrepareAsync(LoadedComparisonProfile loaded, bool acceptChangedFiles=false, CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var validated=Resolve(loaded.Profile,loaded.Location); // Do not trust fabricated resolved paths.
        if(validated.Profile.Engine!=await Task.Run(EngineIdentity,token)) throw new NotSupportedException("El motor/provider del perfil es distinto. Revisa la compatibilidad y crea un perfil nuevo; no se cambia la semántica en silencio.");
        var p=validated.Profile;
        return await OpenAsync(new(validated.LeftPath,p.Left.Table),new(validated.RightPath,p.Right.Table),p.Left.Columns,p.Right.Columns,
            new(p.Left.Key,p.Right.Key),p.Left.Evidence,p.Right.Evidence,acceptChangedFiles,token);
    }

    private static async Task<PreparedProfileComparison> OpenAsync(DatasetReference left, DatasetReference right,
        IReadOnlyList<ColumnSchema> expectedLeft, IReadOnlyList<ColumnSchema> expectedRight, KeyMapping keys,
        FileEvidence? baselineLeft, FileEvidence? baselineRight, bool acceptChanges, CancellationToken token)
    {
        if(left.Format!=DatasetFormat.DuckDb || right.Format!=DatasetFormat.DuckDb) throw new NotSupportedException("El perfil inicial compara exclusivamente tablas DuckDB.");
        RowDiffSession.ValidateContract(new(left,expectedLeft),new(right,expectedRight),keys);
        var a=LocalDuckDbReader.ValidatePath(left.Path); var b=LocalDuckDbReader.ValidatePath(right.Path);
        FileStream? first=null,second=null;
        try
        {
            first=new(a,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
            second=string.Equals(a,b,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal) ? first : new(b,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
            var aHash=await Task.Run(async()=>new FileEvidence(first.Length,Convert.ToHexString(await SHA256.HashDataAsync(first,token))),token);
            var bHash=ReferenceEquals(first,second) ? aHash : await Task.Run(async()=>new FileEvidence(second.Length,Convert.ToHexString(await SHA256.HashDataAsync(second,token))),token);
            bool Changed(FileEvidence? baseline,FileEvidence actual) => baseline!=null && (baseline.Length!=actual.Length || !baseline.Sha256.Equals(actual.Sha256,StringComparison.OrdinalIgnoreCase));
            var aChanged=Changed(baselineLeft,aHash); var bChanged=Changed(baselineRight,bHash);
            if(!acceptChanges && (aChanged||bChanged)) throw new ArgumentException("El hash/tamaño de una fuente cambió. Revisa las rutas y acepta explícitamente archivos cambiados o crea un perfil nuevo.");
            var reader=new LocalSourceReader();
            var aSchema=await reader.DescribeAsync(left with {Path=a},token); var bSchema=await reader.DescribeAsync(right with {Path=b},token);
            if(!aSchema.Schema.Columns.SequenceEqual(expectedLeft) || !bSchema.Schema.Columns.SequenceEqual(expectedRight))
                throw new ArgumentException("El esquema difiere del perfil (orden, nombres, tipos o nulabilidad). Crea un perfil nuevo; no se adapta automáticamente.");
            var quality=new KeyValidation(await reader.CheckKeyAsync(aSchema,keys.LeftColumn,token),await reader.CheckKeyAsync(bSchema,keys.RightColumn,token));
            if(!quality.IsValid) throw new AmbiguousKeyException(quality);
            token.ThrowIfCancellationRequested();
            return new(aSchema.Schema,bSchema.Schema,keys,aHash,bHash,aChanged,bChanged,first,second);
        }
        catch { second?.Dispose(); if(!ReferenceEquals(first,second)) first?.Dispose(); throw; }
    }

    private static LoadedComparisonProfile Resolve(ComparisonProfile profile,string location)
    {
        var path=LocalJsonPath.Absolute(location);
        if(profile.Version!=Version || profile.Policy!=Policy) throw new NotSupportedException("Versión o política de perfil no admitida; no se migra automáticamente.");
        if(string.IsNullOrWhiteSpace(profile.Engine) || profile.Engine.Length>256) throw new ArgumentException("Identidad de motor no válida.");
        string Source(ProfileSource source)
        {
            if(source==null || source.Format!=DatasetFormat.DuckDb || source.Table==null || source.Columns==null || source.Evidence==null ||
                source.Columns.Count is <1 or >32 || source.Columns.Any(c=>c==null || string.IsNullOrEmpty(c.Name) || c.Name.Length>1024 || string.IsNullOrEmpty(c.Type) || c.Type.Length>128) ||
                string.IsNullOrEmpty(source.Key) || source.Key.Length>1024 || string.IsNullOrEmpty(source.Table.Name) || string.IsNullOrEmpty(source.Table.Schema) ||
                source.Table.Name.Length>1024 || source.Table.Schema.Length>1024 || string.IsNullOrWhiteSpace(source.Path) || source.Path.Length>4096 ||
                source.Evidence.Length<0 || source.Evidence.Sha256==null || source.Evidence.Sha256.Length!=64 || source.Evidence.Sha256.Any(c=>!Uri.IsHexDigit(c)))
                throw new ArgumentException("Fuente de perfil no válida: configuración DuckDB acotada, esquema, clave y SHA256 obligatorios.");
            if(!source.Relative) return LocalJsonPath.Absolute(source.Path);
            if(Path.IsPathRooted(source.Path) || source.Path.Contains(':')) throw new ArgumentException("Ruta relativa no válida.");
            return LocalJsonPath.Absolute(Path.GetFullPath(source.Path,Path.GetDirectoryName(path)!));
        }
        var a=Source(profile.Left); var b=Source(profile.Right);
        RowDiffSession.ValidateContract(new(new(a,profile.Left.Table),profile.Left.Columns),new(new(b,profile.Right.Table),profile.Right.Columns),new(profile.Left.Key,profile.Right.Key));
        return new(profile,path,a,b);
    }

    private static string EngineIdentity()
    {
        using var work=new DiffWorkspace(); using var command=work.Connection.CreateCommand();
        command.CommandText="SET enable_external_access=false"; command.ExecuteNonQuery();
        command.CommandText="SELECT library_version || '/' || source_id FROM pragma_version()";
        return Convert.ToString(command.ExecuteScalar(),System.Globalization.CultureInfo.InvariantCulture)+";provider="+typeof(DuckDBConnection).Assembly.GetName().Version;
    }
    private static void CheckDuplicates(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in element.EnumerateObject()) { if(!names.Add(property.Name)) throw new ArgumentException("Perfil con campos duplicados; no se elige uno arbitrariamente."); CheckDuplicates(property.Value); }
        }
        else if(element.ValueKind==JsonValueKind.Array) foreach(var item in element.EnumerateArray()) CheckDuplicates(item);
    }
}
