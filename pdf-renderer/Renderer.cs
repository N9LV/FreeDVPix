using System;
using System.Threading;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

// The caller bounds the lifetime of this isolated first-page renderer.
internal static class Renderer
{
    static void Wait(IAsyncInfo operation)
    {
        while(operation.Status==AsyncStatus.Started)Thread.Sleep(8);
    }

    static T Result<T>(IAsyncOperation<T> operation)
    {
        Wait(operation);
        return operation.GetResults();
    }

    static int Main(string[] args)
    {
        try {
            var file=Result(StorageFile.GetFileFromPathAsync(args[0]));
            var document=Result(PdfDocument.LoadFromFileAsync(file));
            using(var page=document.GetPage(0))
            using(var buffer=new InMemoryRandomAccessStream()){
                var options=new PdfPageRenderOptions();
                if(page.Size.Width>=page.Size.Height)options.DestinationWidth=1600;
                else options.DestinationHeight=1600;
                var render=page.RenderToStreamAsync(buffer,options);
                Wait(render);
                render.GetResults();
                using(var reader=new DataReader(buffer.GetInputStreamAt(0))){
                    var bytes=new byte[checked((int)buffer.Size)];
                    Result<uint>(reader.LoadAsync((uint)bytes.Length));
                    reader.ReadBytes(bytes);
                    using(var output=Console.OpenStandardOutput())output.Write(bytes,0,bytes.Length);
                }
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
    }
}
