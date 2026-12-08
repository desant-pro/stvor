using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.IO;
using GidrNext;

internal static class Program {
[STAThread]
static void Main(string[] args) {
var app=new GidrNext.App(); app.InitializeComponent();
int checks=0;
void Check(bool ok,string reason) {checks++;if(!ok)throw new Exception(reason);}
void Reject(Action action,string reason) {bool failed=false;try{action();}catch(Exception e)when(e is InvalidDataException or ValidationException or JsonException){failed=true;}Check(failed,reason);}
var root=Path.GetFullPath(args[0]);
foreach(var name in new[]{"test","26_QH_corrected"})
{
    string path=Path.Combine(root,name+".aqu"); var bytes=File.ReadAllBytes(path);var digest=SHA256.HashData(bytes);
    var doc=AquImport.Load(path);
    Check(doc.Charts[0].Points.Count==11,"Calculation profile is authoritative");
    Check(doc.Aqu!.SurveyProfile.Count==(name=="test"?11:9),"Survey profile retained separately");
    Check(doc.Ratings.Points.Count==(name=="test"?5:4),"Uncalculated zero rows omitted");
    Check(doc.Ratings.Points.All(p=>p.Discharge>0),"No placeholder interpreted as observed dry flow");
    Check(doc.Charts[0].Date=="","No invented survey date");
    Check(doc.Charts[0].WaterLevel==null,"AQU without an imported observed water stage does not invent one from the lowest bed elevation");
    Check(doc.Charts.Keys.Order().SequenceEqual(new[]{0,2,3,4}),"Imported graphs replace demonstration curves");
    Check(doc.Ratings.RoughnessN==null&&doc.Ratings.EnergySlope==null,"Unparsed calculation parameters remain unknown");
    Check(doc.Ratings.Points[^1].Discharge==(name=="test"?40.47753234535185:20.307479168422223),"Exact float64 discharge retained");
    var temporary=Path.Combine(root,name+".gidro");
    try
    {
        var json=WorkspaceFiles.Serialize(doc);File.WriteAllText(temporary,json);
        var loaded=WorkspaceFiles.Load(temporary);
        Check(loaded.Format==WorkspaceFiles.Format,"Versioned format identity");
        Check(loaded.Aqu!.OriginalBytes.SequenceEqual(bytes),"All original AQU bytes survive round trip");
        Check(loaded.Ratings.Points[^1].Discharge==doc.Ratings.Points[^1].Discharge,"Exact numbers round trip");
        var desktop=new MainWindow();
        typeof(MainWindow).GetMethod("LoadWorkspace",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(desktop,[temporary]);
        Check(((System.Windows.Controls.Button)desktop.FindName("AquInfoButton")).Visibility==System.Windows.Visibility.Visible,"Actual desktop load exposes source report");
        loaded.Aqu.OriginalBytes[0]^=1; Reject(()=>WorkspaceFiles.Serialize(loaded),"Archive corruption rejected");
        File.WriteAllText(temporary,json.Replace("GidroProject","Unrelated")); Reject(()=>WorkspaceFiles.Load(temporary),"Foreign format rejected");
        var badVersion=System.Text.Json.Nodes.JsonNode.Parse(json)!;badVersion["Version"]=99;
        File.WriteAllText(temporary,badVersion.ToJsonString());Reject(()=>WorkspaceFiles.Load(temporary),"Unknown version rejected");
        badVersion.AsObject().Remove("Version");File.WriteAllText(temporary,badVersion.ToJsonString());Reject(()=>WorkspaceFiles.Load(temporary),"Missing version rejected");
        File.WriteAllText(temporary,json.Replace("\"Format\": \"GidroProject\",","\"FutureMetadata\": {\"value\": 42}, \"Format\": \"GidroProject\","));
        Check(WorkspaceFiles.Serialize(WorkspaceFiles.Load(temporary)).Contains("FutureMetadata"),"Unknown root metadata retained");
    }
    finally{File.Delete(temporary);}
    // Every truncated prefix exercises boundaries and framing, including terminal records.
    for(int i=0;i<bytes.Length;i++) {int end=i;Reject(()=>AquImport.Parse(bytes[..end],name),"Truncation accepted at "+end);}
    var corrupt=bytes.ToArray();BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(1186),int.MaxValue);
    Reject(()=>AquImport.Parse(corrupt,name),"Out-of-file block endpoint rejected");
    corrupt=bytes.ToArray();BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(1214),int.MaxValue);
    Reject(()=>AquImport.Parse(corrupt,name),"Oversized record data rejected");
    int block=1185; while(bytes[block]!=12)block=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(block+1));
    corrupt=bytes.ToArray();corrupt[block+18+2+2*26+24]=0;
    Check(AquImport.Parse(corrupt,name).Ratings.Points.Count==0,"Internal excluded row cannot be bridged by interpolation");
    Check(SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(digest),"Original source untouched");
}
var legacy=WorkspaceFiles.Load(Path.GetFullPath(args[1]));
Check(legacy.Charts.Count>0,"Legacy gidrnext still opens");
Console.WriteLine($"PASS: {checks} import/persistence checks; real AQU fixtures, every truncated prefix, round trip, archive integrity, legacy compatibility.");

}}
