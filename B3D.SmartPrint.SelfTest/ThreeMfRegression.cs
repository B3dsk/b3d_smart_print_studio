using System.IO.Compression;
using System.Numerics;
using B3D.SmartPrint.Core;
static class ThreeMfRegression
{
    const string Ns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
    const string Prod="http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
    static string Wrap(string resources,string build="")=>$"<model xmlns='{Ns}' xmlns:p='{Prod}' unit='millimeter'><resources>{resources}</resources>{build}</model>";
    const string Mesh="<object id='1'><mesh><vertices><vertex x='0' y='0' z='0'/><vertex x='10' y='0' z='0'/><vertex x='0' y='10' z='0'/></vertices><triangles><triangle v1='0' v2='1' v3='2'/></triangles></mesh></object>";
    public static void Run(Action<bool,string> check)
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".3mf");
        void Create(string model,string part)
        {
            if(File.Exists(path))File.Delete(path);
            using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
            void Entry(string name,string body){using var writer=new StreamWriter(zip.CreateEntry(name).Open());writer.Write(body);}
            Entry("_rels/.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='r1' Type='http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel' Target='/3D/main.model'/></Relationships>");
            Entry("3D/main.model",model);Entry("3D/Objects/a.model",part);Entry("3D/Objects/b.model",Wrap(Mesh));
        }
        try
        {
            var top="<object id='1'><components><component objectid='1' p:path='/3D/Objects/a.model' transform='1 0 0 0 1 0 0 0 1 5 0 0'/><component objectid='1' p:path='Objects/b.model' transform='1 0 0 0 1 0 0 0 1 25 0 0'/></components></object>";
            var build="<build><item objectid='1' transform='1 0 0 0 1 0 0 0 1 10 20 0'/><item objectid='99' printable='false'/></build>";
            Create(Wrap(top,build),Wrap(Mesh));
            var m=ThreeMfEngine.Load(path);
            check(m.Count==2&&m.Bounds().Min==new Vector3(15,20,0)&&m.Bounds().Max==new Vector3(45,30,0),"3MF external parts, duplicate local IDs, relative and absolute paths, transforms");
            Create(Wrap(top,build),Wrap("<object id='1'><components><component objectid='1' p:path='../main.model'/></components></object>"));
            try{ThreeMfEngine.Load(path);throw new Exception("Cycle accepted");}catch(InvalidDataException){check(true,"3MF cross-document cycle rejected");}
            Create(Wrap(top.Replace("Objects/b.model","Objects/missing.model"),build),Wrap(Mesh));
            try{ThreeMfEngine.Load(path);throw new Exception("Missing part accepted");}catch(InvalidDataException){check(true,"3MF missing external part rejected");}
            Create(Wrap(top.Replace("/3D/Objects/a.model","../../outside.model"),build),Wrap(Mesh));
            try{ThreeMfEngine.Load(path);throw new Exception("Traversal accepted");}catch(InvalidDataException){check(true,"3MF archive traversal rejected");}
        }
        finally{File.Delete(path);}
    }
}
