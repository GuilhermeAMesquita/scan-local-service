using OpenCvSharp;
using Point = OpenCvSharp.Point;
using Size = OpenCvSharp.Size;
using System.Text.Json;

internal static class ImageProcessingSelfTests
{
    public static int Run()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var results = new List<object>();
        void Test(string name, Action action)
        {
            try { action(); results.Add(new { name, passed = true, error = (string?)null }); }
            catch (Exception ex) { results.Add(new { name, passed = false, error = ex.ToString() }); }
        }
        Test("Native OpenCV carrega e recorta margens brancas", () =>
        {
            using var image = WhiteScan();
            var result = ScannerImageProcessing.Process(Png(image));
            Require(result.Changed && result.Width < 800 && result.Height < 1000, "Margens não foram reduzidas.");
            using var output = Cv2.ImDecode(result.Bytes, ImreadModes.Color);
            Require(ColorCount(output, true) >= ColorCount(image, true) * .98, "Marca azul foi cortada.");
        });
        Test("Meia página clara sobre fundo escuro preserva papel inteiro", () =>
        {
            using var image = new Mat(1400, 1100, MatType.CV_8UC3, new Scalar(25,25,25));
            Cv2.Rectangle(image, new Rect(280,180,500,1000), Scalar.White, -1);
            Cv2.PutText(image,"DOCUMENTO DE TESTE",new Point(300,270),HersheyFonts.HersheySimplex,.7,Scalar.Black,2);
            Cv2.Line(image,new Point(300,1155),new Point(750,1155),new Scalar(255,0,0),3);
            var result = ScannerImageProcessing.Process(Png(image));
            Require(result.Changed && result.Mode == "bordas-do-documento", "Borda do papel não detectada.");
            Require(result.Width >= 500 && result.Height >= 1000, "Parte do papel foi cortada.");
            using var output = Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,true) >= ColorCount(image,true)*.98,"Assinatura na borda foi cortada.");
        });
        Test("Papel inclinado e alinhado sem eliminar assinatura", () =>
        {
            using var image = new Mat(1400,1100,MatType.CV_8UC3,new Scalar(25,25,25));
            Cv2.Rectangle(image,new Rect(280,180,500,1000),Scalar.White,-1);
            Cv2.PutText(image,"TESTE SINTETICO",new Point(300,300),HersheyFonts.HersheySimplex,.8,Scalar.Black,2);
            Cv2.Line(image,new Point(300,1130),new Point(750,1130),new Scalar(255,0,0),4);
            using var rotation=Cv2.GetRotationMatrix2D(new Point2f(550,700),5,1);
            using var tilted=new Mat();
            Cv2.WarpAffine(image,tilted,rotation,image.Size(),InterpolationFlags.Linear,BorderTypes.Constant,new Scalar(25,25,25));
            var result=ScannerImageProcessing.Process(Png(tilted));
            Require(result.Changed && Math.Abs(result.Angle)>3 && Math.Abs(result.Angle)<7,"Inclinação não corrigida.");
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,true)>=ColorCount(tilted,true)*.90,"Assinatura não preservada após rotação.");
            // Reprocessing an aligned page must not rotate it back.
            var again=ScannerImageProcessing.Process(result.Bytes);
            Require(Math.Abs(again.Angle)<.8,"Sentido da rotação está incorreto.");
        });
        Test("Dois documentos na mesa permanecem juntos", () =>
        {
            using var image=new Mat(1400,1100,MatType.CV_8UC3,new Scalar(25,25,25));
            Cv2.Rectangle(image,new Rect(180,180,500,300),Scalar.White,-1);
            Cv2.Rectangle(image,new Rect(260,760,500,300),Scalar.White,-1);
            Cv2.Circle(image,new Point(320,330),35,new Scalar(255,0,0),-1);
            Cv2.Circle(image,new Point(500,900),35,new Scalar(0,0,255),-1);
            var result=ScannerImageProcessing.Process(Png(image));
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,true)>=ColorCount(image,true)*.98,"Primeiro documento perdido.");
            Require(ColorCount(output,false)>=ColorCount(image,false)*.98,"Segundo documento perdido.");
        });
        Test("Marca muito clara perto da borda não e descartada", () =>
        {
            using var image=WhiteScan();
            Cv2.Line(image,new Point(1030,1320),new Point(1070,1330),new Scalar(250,250,250),2);
            var result=ScannerImageProcessing.Process(Png(image));
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            using var mask=new Mat();
            Cv2.InRange(output,new Scalar(248,248,248),new Scalar(251,251,251),mask);
            Require(Cv2.CountNonZero(mask)>30,"Marca clara foi cortada.");
        });
        Test("Moldura inclinada da mesa não é confundida com limite do documento", () =>
        {
            using var image=WhiteScan();
            Cv2.Rectangle(image,new Rect(8,8,1084,1384),Scalar.Black,8);
            // A document/table frame in the interior must survive too.
            Cv2.Rectangle(image,new Rect(320,340,430,560),Scalar.Black,2);
            using var rotation=Cv2.GetRotationMatrix2D(new Point2f(550,700),-1.12,1);
            using var tilted=new Mat();
            Cv2.WarpAffine(image,tilted,rotation,image.Size(),InterpolationFlags.Linear,BorderTypes.Constant,Scalar.White);
            var result=ScannerImageProcessing.Process(Png(tilted));
            Require(result.Changed && result.Width<900 && result.Height<1150,"Moldura do scanner continuou definindo o recorte.");
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,true)>=ColorCount(tilted,true)*.90,"Assinatura perdida ao remover moldura.");
        });
        Test("Linha e marca claras próximas da borda continuam preservadas", () =>
        {
            using var image=WhiteScan();
            Cv2.Rectangle(image,new Rect(8,8,1084,1384),Scalar.Black,8);
            Cv2.Line(image,new Point(1030,1100),new Point(1070,1110),new Scalar(250,250,250),2);
            var result=ScannerImageProcessing.Process(Png(image));
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            using var mask=new Mat();
            Cv2.InRange(output,new Scalar(248,248,248),new Scalar(251,251,251),mask);
            Require(Cv2.CountNonZero(mask)>30,"Marca próxima da borda removida como moldura.");
        });
        Test("Imagem em branco permanece byte a byte igual", () =>
        {
            using var image=new Mat(900,650,MatType.CV_8UC3,Scalar.White);
            byte[] bytes=Png(image);var result=ScannerImageProcessing.Process(bytes);
            Require(!result.Changed && result.Bytes.SequenceEqual(bytes),"Imagem vazia alterada.");
        });
        Test("Fundo incerto e mantido", () =>
        {
            using var image=new Mat(900,650,MatType.CV_8UC3,new Scalar(180,180,180));
            byte[] bytes=Png(image);var result=ScannerImageProcessing.Process(bytes);
            Require(!result.Changed && result.Bytes.SequenceEqual(bytes),"Imagem incerta alterada.");
        });
        Test("Desativar ajuste preserva bytes originais", () =>
        {
            using var image=WhiteScan();byte[] bytes=Png(image);
            Require(ScannerImageProcessing.Process(bytes,false).Bytes.SequenceEqual(bytes),"Opt-out ignorado.");
        });
        Test("Arquivo invalido volta ao original sem falhar digitalizacao", () =>
        {
            byte[] bytes={1,2,3,4};var result=ScannerImageProcessing.Process(bytes);
            Require(!result.Changed && result.Bytes.SequenceEqual(bytes),"Fallback inválido.");
        });
        Test("PDF de cupom preserva proporção recortada sem folha A4", () =>
        {
            using var image = new Mat(1200,400,MatType.CV_8UC3,Scalar.White);
            Cv2.PutText(image,"CUPOM TESTE",new Point(30,100),HersheyFonts.HersheySimplex,.7,Scalar.Black,2);
            byte[] pdf = ScanPdfDocument.Generate(Png(image));
            string text = System.Text.Encoding.Latin1.GetString(pdf);
            var box = System.Text.RegularExpressions.Regex.Match(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
            Require(box.Success,"Dimensões da página PDF não encontradas.");
            double w=double.Parse(box.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
            double h=double.Parse(box.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture);
            Require(Math.Abs(w/h-1.0/3)<.002,"PDF adicionou margens ou mudou proporção do cupom.");
        });
        Test("Documento claro em mesa clara texturizada usa contorno interno", () =>
        {
            using var image=PaleBed();
            var result=ScannerImageProcessing.Process(Png(image));
            Require(result.Mode=="contorno-interno-do-documento" && result.Width<600 && result.Height<1100,"Mesa clara foi confundida com documento.");
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,true)>=ColorCount(image,true)*.95,"Contorno cortou marca do documento.");
        });
        Test("Texto fora de uma tabela impede recorte pelo contorno interno", () =>
        {
            using var image=PaleBed();
            Cv2.PutText(image,"ASSINATURA FORA",new Point(650,1190),HersheyFonts.HersheySimplex,.8,Scalar.Black,2);
            var result=ScannerImageProcessing.Process(Png(image));
            Require(result.Mode!="contorno-interno-do-documento","Texto fora do contorno foi ignorado.");
        });
        Test("Dois documentos claros separados são mantidos", () =>
        {
            using var image=PaleBed();
            Cv2.Rectangle(image,new Rect(720,300,210,450),new Scalar(245,245,245),-1);
            Cv2.Rectangle(image,new Rect(720,300,210,450),new Scalar(90,70,70),3);
            Cv2.Circle(image,new Point(820,500),35,new Scalar(0,0,255),-1);
            var result=ScannerImageProcessing.Process(Png(image));
            using var output=Cv2.ImDecode(result.Bytes,ImreadModes.Color);
            Require(ColorCount(output,false)>=ColorCount(image,false)*.95,"Segundo documento claro foi eliminado.");
            Require(ColorCount(output,true)>=ColorCount(image,true)*.95,"Primeiro documento claro foi eliminado.");
        });
        string path=Path.Combine(AppContext.BaseDirectory,"image-processing-self-test.json");
        File.WriteAllText(path,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        return results.Any(r=>JsonSerializer.Serialize(r).Contains("\"passed\":false"))?1:0;
    }
    private static Mat PaleBed()
    {
        var image=new Mat(1400,1100,MatType.CV_8UC3);
        for(int y=0;y<1400;y++)
        {
            int shade=230+(int)(18.0*y/1400);
            Cv2.Line(image,new Point(0,y),new Point(1099,y),new Scalar(shade,shade+2,Math.Min(255,shade+5)));
        }
        Cv2.Rectangle(image,new Rect(8,8,1084,1384),new Scalar(40,40,40),8);
        Cv2.Rectangle(image,new Rect(320,200,280,850),new Scalar(245,245,245),-1);
        Cv2.Rectangle(image,new Rect(320,200,280,850),new Scalar(90,70,70),3);
        for(int i=0;i<9;i++) Cv2.PutText(image,"TESTE",new Point(350,270+i*70),HersheyFonts.HersheySimplex,.7,Scalar.Black,2);
        Cv2.Line(image,new Point(350,970),new Point(560,970),new Scalar(255,0,0),3);
        return image;
    }
    private static Mat WhiteScan()
    {
        var image=new Mat(1400,1100,MatType.CV_8UC3,Scalar.White);
        for(int i=0;i<6;i++)Cv2.PutText(image,"RECIBO DE TESTE",new Point(360,400+i*70),HersheyFonts.HersheySimplex,.7,Scalar.Black,2);
        Cv2.Line(image,new Point(360,850),new Point(700,850),new Scalar(255,0,0),3);
        return image;
    }
    private static byte[] Png(Mat image){Cv2.ImEncode(".png",image,out var bytes);return bytes;}
    private static int ColorCount(Mat image,bool blue)
    {
        using var mask=new Mat();
        Cv2.InRange(image,blue?new Scalar(120,0,0):new Scalar(0,0,120),blue?new Scalar(255,110,110):new Scalar(110,110,255),mask);
        return Cv2.CountNonZero(mask);
    }
    private static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
}
