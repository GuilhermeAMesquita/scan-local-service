using OpenCvSharp;
using Point = OpenCvSharp.Point;
using Size = OpenCvSharp.Size;

internal sealed record ProcessedScan(byte[] Bytes, bool Changed, double Angle, string Mode,
    int OriginalWidth, int OriginalHeight, int Width, int Height);

internal static class ScannerImageProcessing
{
    // Local-only image processing; no OCR, upload or document-content logging.
    public static ProcessedScan Process(byte[] bytes, bool enabled = true)
    {
        if (!enabled || bytes.Length == 0) return new(bytes, false, 0, "original", 0, 0, 0, 0);
        try { return ProcessCore(bytes); }
        catch (Exception error)
        {
            ScannerDiagnostics.AppendLog($"Ajuste automático indisponível; imagem original preservada | {error.GetType().Name}");
            return new(bytes, false, 0, "original-fallback", 0, 0, 0, 0);
        }
    }

    private static ProcessedScan ProcessCore(byte[] bytes)
    {
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty() || original.Width < 64 || original.Height < 64 ||
            (long)original.Width * original.Height > 60_000_000)
            return new(bytes, false, 0, "original", 0, 0, 0, 0);
        int width = original.Width, height = original.Height;
        double scale = Math.Min(1, 1400.0 / Math.Max(width, height));
        using var small = new Mat();
        Cv2.Resize(original, small, new Size(), scale, scale, InterpolationFlags.Area);
        using var gray = new Mat();
        Cv2.CvtColor(small, gray, ColorConversionCodes.BGR2GRAY);
        var pages = DetectPages(gray);
        bool outlined = false;
        if(pages.Count==0 || (pages.Count==1 && pages[0].Size.Width*pages[0].Size.Height>gray.Width*gray.Height*.80))
        {
            var innerPages=DetectOutlinedPages(gray);
            if(innerPages.Count>0) { pages=innerPages; outlined=true; }
        }
        double angle = 0;
        string mode;
        Rect? crop;
        using var working = original.Clone();
        if (pages.Count > 0)
        {
            // Multiple physical documents stay together; never select only the
            // largest card/receipt and silently throw the other one away.
            var angles = pages.Select(PageAngle).ToArray();
            double proposed = angles.Average();
            if (angles.All(a => Math.Abs(a - proposed) < .6) && Math.Abs(proposed) is >= .3 and <= 10)
                angle = proposed;
            using var rotation = Rotation(width, height, angle, out var size);
            Cv2.WarpAffine(original, working, rotation, size, InterpolationFlags.Linear,
                BorderTypes.Constant, Scalar.White);
            var points = pages.SelectMany(p => p.Points()).Select(p => Transform(
                new Point2f((float)(p.X / scale), (float)(p.Y / scale)), rotation)).ToArray();
            crop = PaddedBounds(points, working.Width, working.Height, Math.Max(16, Math.Min(width, height) * .018));
            mode = outlined ? "contorno-interno-do-documento" : "bordas-do-documento";
            // A near-full-frame rectangle can be the scanner bed, not the paper.
            // Look for content after discarding only long edge-confined frame
            // components. Never discard a second document or isolated edge mark.
            if (pages.Count == 1 && pages[0].Size.Width * pages[0].Size.Height > gray.Width * gray.Height * .80)
            {
                var content = ContentBounds(working, removeScannerFrame: true);
                if (content is not null && (content.Value.Width < crop.Value.Width * .97 ||
                    content.Value.Height < crop.Value.Height * .97))
                {
                    crop = content;
                    mode = "conteudo-sem-moldura-do-scanner";
                }
            }
        }
        else
        {
            // When paper and scanner lid are both white, preserve every visible
            // mark and trim only near-white outer margins, with generous padding.
            // Dark/ambiguous backgrounds fall back to the untouched original.
            if (!WhiteBackground(gray))
            {
                using var edgeMask = new Mat();
                Cv2.Threshold(gray, edgeMask, 252, 255, ThresholdTypes.BinaryInv);
                if (!RemoveScannerFrame(edgeMask)) return Original(bytes, width, height);
            }
            angle = TextAngle(gray);
            if (angle != 0)
            {
                using var rotation = Rotation(width, height, angle, out var size);
                Cv2.WarpAffine(original, working, rotation, size, InterpolationFlags.Linear,
                    BorderTypes.Constant, Scalar.White);
            }
            crop = ContentBounds(working, removeScannerFrame: true);
            mode = "margens-brancas";
        }
        if (crop is null) return Original(bytes, width, height);
        var bounds = crop.Value;
        bool cropped = bounds.Width < working.Width * .97 || bounds.Height < working.Height * .97;
        if (!cropped && angle == 0) return Original(bytes, width, height);
        using var output = new Mat(working, bounds);
        Cv2.ImEncode(".png", output, out var result);
        return new(result, true, angle, mode, width, height, output.Width, output.Height);
    }

    private static ProcessedScan Original(byte[] bytes, int w, int h) =>
        new(bytes, false, 0, "original", w, h, w, h);

    private static List<RotatedRect> DetectPages(Mat gray)
    {
        using var blur = new Mat();
        using var mask = new Mat();
        Cv2.GaussianBlur(gray, blur, new Size(5, 5), 0);
        Cv2.Threshold(blur, mask, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External,
            ContourApproximationModes.ApproxSimple);
        var pages = new List<RotatedRect>();
        foreach (var contour in contours)
        {
            double area = Cv2.ContourArea(contour);
            if (area < gray.Width * gray.Height * .004) continue;
            var polygon = Cv2.ApproxPolyDP(contour, Cv2.ArcLength(contour, true) * .018, true);
            if (polygon.Length != 4 || !Cv2.IsContourConvex(polygon)) continue;
            var rect = Cv2.MinAreaRect(polygon);
            double rectArea = rect.Size.Width * rect.Size.Height;
            if (rectArea <= 0 || area / rectArea < .90 || Math.Min(rect.Size.Width, rect.Size.Height) < 35) continue;
            using var inside = new Mat(gray.Size(), MatType.CV_8UC1, Scalar.Black);
            Cv2.FillConvexPoly(inside, polygon, Scalar.White);
            using var ring = new Mat();
            using var expanded = new Mat();
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(17, 17));
            Cv2.Dilate(inside, expanded, kernel);
            Cv2.Subtract(expanded, inside, ring);
            if (Cv2.CountNonZero(ring) < 50) continue;
            double pageMean = Cv2.Mean(gray, inside).Val0;
            double outsideMean = Cv2.Mean(gray, ring).Val0;
            // Printed tables/QR frames on white paper are not paper boundaries.
            if (pageMean < 150 || pageMean - outsideMean < 22) continue;
            pages.Add(rect);
        }
        return pages;
    }

    private static List<RotatedRect> DetectOutlinedPages(Mat gray)
    {
        using var blur = new Mat(); using var edges = new Mat();
        Cv2.GaussianBlur(gray, blur, new Size(5,5), 0);
        Cv2.Canny(blur, edges, 35, 100);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5,5));
        Cv2.MorphologyEx(edges, edges, MorphTypes.Close, kernel);
        Cv2.FindContours(edges, out Point[][] contours, out _, RetrievalModes.List, ContourApproximationModes.ApproxSimple);
        using var inverse = new Mat(); using var distance = new Mat();
        Cv2.BitwiseNot(edges, inverse);
        Cv2.DistanceTransform(inverse, distance, DistanceTypes.L2, DistanceTransformMasks.Mask3);
        var candidates = new List<RotatedRect>();
        foreach (var contour in contours)
        {
            var hull = Cv2.ConvexHull(contour);
            double area = Cv2.ContourArea(hull);
            if (area < gray.Width*gray.Height*.01 || area > gray.Width*gray.Height*.80) continue;
            var polygon = Cv2.ApproxPolyDP(hull, Cv2.ArcLength(hull,true)*.018,true);
            if (polygon.Length != 4 || !Cv2.IsContourConvex(polygon)) continue;
            var rect = Cv2.MinAreaRect(polygon);
            if (Math.Min(rect.Size.Width,rect.Size.Height)<40 || area/(rect.Size.Width*rect.Size.Height)<.85) continue;
            var corners = rect.Points(); var support = new List<double>();
            for(int side=0;side<4;side++)
            {
                var a=corners[side]; var b=corners[(side+1)%4]; int hits=0;
                for(int i=0;i<100;i++)
                {
                    double t=i/99.0;
                    int x=Math.Clamp((int)Math.Round(a.X*(1-t)+b.X*t),0,gray.Width-1);
                    int y=Math.Clamp((int)Math.Round(a.Y*(1-t)+b.Y*t),0,gray.Height-1);
                    if(distance.At<float>(y,x)<4) hits++;
                }
                support.Add(hits/100.0);
            }
            if(support.Count(s=>s>=.65)<3 || support.Min()<.25) continue;
            candidates.Add(rect);
        }
        // Prefer containing rectangles; keep all separate documents together.
        var pages = new List<RotatedRect>();
        foreach(var rect in candidates.OrderByDescending(r=>r.Size.Width*r.Size.Height))
        {
            if(pages.Any(outer=>rect.Points().All(p=>Cv2.PointPolygonTest(outer.Points(),p,true)>=-8))) continue;
            pages.Add(rect);
        }
        if(pages.Count==0) return pages;
        using var included = new Mat(gray.Size(),MatType.CV_8UC1,Scalar.Black);
        foreach(var page in pages) Cv2.FillConvexPoly(included,page.Points().Select(p=>new Point((int)p.X,(int)p.Y)).ToArray(),Scalar.White);
        using var padding = Cv2.GetStructuringElement(MorphShapes.Rect,new Size(17,17));
        Cv2.Dilate(included,included,padding);
        using var outside = new Mat(); Cv2.BitwiseNot(included,outside);
        int band=Math.Max(2,(int)(Math.Min(gray.Width,gray.Height)*.045));
        using(var top=new Mat(outside,new Rect(0,0,gray.Width,band))) top.SetTo(Scalar.Black);
        using(var bottom=new Mat(outside,new Rect(0,gray.Height-band,gray.Width,band))) bottom.SetTo(Scalar.Black);
        using(var left=new Mat(outside,new Rect(0,0,band,gray.Height))) left.SetTo(Scalar.Black);
        using(var right=new Mat(outside,new Rect(gray.Width-band,0,band,gray.Height))) right.SetTo(Scalar.Black);
        // Flat white backgrounds already use the faint-mark-preserving path.
        if(Cv2.CountNonZero(outside)<100 || Cv2.Mean(gray,outside).Val0>250) return new();
        using var ink=new Mat(); Cv2.Threshold(gray,ink,190,255,ThresholdTypes.BinaryInv);
        Cv2.BitwiseAnd(ink,outside,ink);
        using var grouped=new Mat();
        using var grouping=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(9,5));
        Cv2.Dilate(ink,grouped,grouping);
        Cv2.FindContours(grouped,out Point[][] groups,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        foreach(var group in groups)
        {
            var bounds=Cv2.BoundingRect(group);
            if(bounds.Width<32 && bounds.Height<32) continue;
            using var region=new Mat(ink,bounds);
            if(Cv2.CountNonZero(region)>=24) return new(); // Unexplained text/signature/other document outside: keep original route.
        }
        return pages;
    }

    private static bool WhiteBackground(Mat gray)
    {
        int n = Math.Max(2, Math.Min(gray.Width, gray.Height) / 30);
        var means = new[] { new Rect(0, 0, n, n), new Rect(gray.Width-n, 0, n, n),
            new Rect(0, gray.Height-n, n, n), new Rect(gray.Width-n, gray.Height-n, n, n) }
            .Select(r => { using var part = new Mat(gray, r); return Cv2.Mean(part).Val0; }).ToArray();
        return means.All(x => x >= 238) && means.Max() - means.Min() < 12;
    }

    private static Rect? ContentBounds(Mat image, bool removeScannerFrame = false)
    {
        using var gray = new Mat();
        using var ink = new Mat();
        using var points = new Mat();
        Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        Cv2.Threshold(gray, ink, 252, 255, ThresholdTypes.BinaryInv);
        if (removeScannerFrame) RemoveScannerFrame(ink);
        Cv2.FindNonZero(ink, points);
        if (points.Empty() || Cv2.CountNonZero(ink) < 40) return null;
        var r = Cv2.BoundingRect(points);
        if (r.Width < 40 || r.Height < 20) return null;
        int padding = Math.Max(24, (int)(Math.Min(image.Width, image.Height) * .025));
        int left = Math.Max(0, r.Left-padding), top = Math.Max(0, r.Top-padding);
        int right = Math.Min(image.Width, r.Right+padding), bottom = Math.Min(image.Height, r.Bottom+padding);
        return new Rect(left, top, right-left, bottom-top);
    }

    private static bool RemoveScannerFrame(Mat ink)
    {
        int band = Math.Max(8, (int)(Math.Min(ink.Width, ink.Height) * .045));
        if (ink.Width <= band * 2 || ink.Height <= band * 2) return false;
        bool removed = false;
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        int count = Cv2.ConnectedComponentsWithStats(ink, labels, stats, centroids);
        using var core = new Mat(labels, new Rect(band, band, ink.Width-band*2, ink.Height-band*2));
        using var mask = new Mat();
        using var coreMask = new Mat();
        for (int label = 1; label < count; label++)
        {
            int x=stats.At<int>(label,0), y=stats.At<int>(label,1);
            int w=stats.At<int>(label,2), h=stats.At<int>(label,3);
            bool peripheral = x < band || y < band || x+w > ink.Width-band || y+h > ink.Height-band;
            if (!peripheral || (w < ink.Width * .80 && h < ink.Height * .80)) continue;
            Cv2.InRange(core, new Scalar(label), new Scalar(label), coreMask);
            if (Cv2.CountNonZero(coreMask) > 0) continue;
            Cv2.InRange(labels, new Scalar(label), new Scalar(label), mask);
            ink.SetTo(Scalar.Black, mask);
            removed = true;
        }
        return removed;
    }

    private static double TextAngle(Mat gray)
    {
        using var edges = new Mat();
        Cv2.Canny(gray, edges, 60, 160);
        var lines = Cv2.HoughLinesP(edges, 1, Math.PI / 720, 60,
            Math.Max(45, gray.Width * .12), 12);
        var angles = lines.Select(l => Math.Atan2(l.P2.Y-l.P1.Y, l.P2.X-l.P1.X)*180/Math.PI)
            .Where(a => Math.Abs(a) <= 7).OrderBy(a => a).ToArray();
        if (angles.Length < 5) return 0;
        double median = angles[angles.Length/2];
        var consensus = angles.Where(a => Math.Abs(a-median) < .6).ToArray();
        if (consensus.Length < 5 || consensus.Length < angles.Length * .75 || Math.Abs(median) < .3) return 0;
        return consensus.Average();
    }

    private static double PageAngle(RotatedRect r) => r.Points().Zip(r.Points().Skip(1).Append(r.Points()[0]),
        (a,b) => { double angle = Math.Atan2(b.Y-a.Y,b.X-a.X)*180/Math.PI;
            while(angle > 90) angle-=180; while(angle < -90) angle+=180; return angle; })
        .OrderBy(a => Math.Abs(a)).First();

    private static Mat Rotation(int width, int height, double angle, out Size outputSize)
    {
        double radians = angle * Math.PI / 180;
        int w = (int)Math.Ceiling(width*Math.Abs(Math.Cos(radians))+height*Math.Abs(Math.Sin(radians)));
        int h = (int)Math.Ceiling(height*Math.Abs(Math.Cos(radians))+width*Math.Abs(Math.Sin(radians)));
        var matrix = Cv2.GetRotationMatrix2D(new Point2f(width/2f,height/2f), angle, 1);
        matrix.Set(0,2,matrix.At<double>(0,2)+(w-width)/2.0);
        matrix.Set(1,2,matrix.At<double>(1,2)+(h-height)/2.0);
        outputSize = new Size(w,h);
        return matrix;
    }

    private static Point2f Transform(Point2f p, Mat m) => new(
        (float)(m.At<double>(0,0)*p.X+m.At<double>(0,1)*p.Y+m.At<double>(0,2)),
        (float)(m.At<double>(1,0)*p.X+m.At<double>(1,1)*p.Y+m.At<double>(1,2)));

    private static Rect PaddedBounds(Point2f[] points, int w, int h, double padding)
    {
        int left=Math.Max(0,(int)Math.Floor(points.Min(p=>p.X)-padding));
        int top=Math.Max(0,(int)Math.Floor(points.Min(p=>p.Y)-padding));
        int right=Math.Min(w,(int)Math.Ceiling(points.Max(p=>p.X)+padding));
        int bottom=Math.Min(h,(int)Math.Ceiling(points.Max(p=>p.Y)+padding));
        return new Rect(left,top,Math.Max(1,right-left),Math.Max(1,bottom-top));
    }
}
