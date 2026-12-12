using System.Runtime.InteropServices;
using Sde.Core.ElevationCertificates;

namespace Sde.App.Services;

/// <summary>
/// Reads the text on a scanned PDF with Apple's Vision framework, in this process through the Objective-C runtime (no
/// helper program): each page is drawn into a bitmap with Core Graphics and handed to a VNRecognizeTextRequest.
/// Mac only; elsewhere <see cref="IsAvailable"/> is false.
/// </summary>
public static class MacOcr
{
	private const string ObjC = "/usr/lib/libobjc.A.dylib";
	private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
	private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
	private const string VisionPath = "/System/Library/Frameworks/Vision.framework/Vision";

	/// <summary>About 250 dpi: small print on a scanned form is read reliably, and a letter page stays near 2,100 by 2,750 pixels.</summary>
	private const double Scale = 250.0 / 72.0;

	/// <summary>A page larger than this (pixels, longest side) is drawn smaller so a huge scan can't use all the memory.</summary>
	private const double MaxPixels = 6000;

	/// <summary>A certificate is a handful of pages; the rest of a long file isn't read.</summary>
	private const int MaxPages = 12;

	public static bool IsAvailable => OperatingSystem.IsMacOS();

	[StructLayout(LayoutKind.Sequential)]
	private struct CGRect
	{
		public double X, Y, Width, Height;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct CGAffineTransform
	{
		public double A, B, C, D, Tx, Ty;
	}

	[DllImport(ObjC, EntryPoint = "objc_getClass")] private static extern IntPtr GetClass(string name);
	[DllImport(ObjC, EntryPoint = "sel_registerName")] private static extern IntPtr Selector(string name);
	[DllImport(ObjC)] private static extern IntPtr objc_autoreleasePoolPush();
	[DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendObject(IntPtr receiver, IntPtr selector, IntPtr a);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendObjects(IntPtr receiver, IntPtr selector, IntPtr a, IntPtr b);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nuint SendCount(IntPtr receiver, IntPtr selector);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendInt(IntPtr receiver, IntPtr selector, nint value);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);
	[DllImport(ObjC, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool Perform(IntPtr receiver, IntPtr selector, IntPtr requests, ref IntPtr error);

	// A CGRect comes back in registers on Apple silicon (objc_msgSend) and through a hidden pointer on Intel (objc_msgSend_stret).
	[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern CGRect SendRect(IntPtr receiver, IntPtr selector);
	[DllImport(ObjC, EntryPoint = "objc_msgSend_stret")] private static extern void SendRectStret(out CGRect result, IntPtr receiver, IntPtr selector);

	[DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr cf);
	[DllImport(CoreFoundation)] private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] buffer, nint length, [MarshalAs(UnmanagedType.I1)] bool isDirectory);

	[DllImport(CoreGraphics)] private static extern IntPtr CGPDFDocumentCreateWithURL(IntPtr url);
	[DllImport(CoreGraphics)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CGPDFDocumentIsUnlocked(IntPtr document);
	[DllImport(CoreGraphics)] private static extern nuint CGPDFDocumentGetNumberOfPages(IntPtr document);
	[DllImport(CoreGraphics)] private static extern IntPtr CGPDFDocumentGetPage(IntPtr document, nuint pageNumber);
	[DllImport(CoreGraphics)] private static extern CGRect CGPDFPageGetBoxRect(IntPtr page, int box);
	[DllImport(CoreGraphics)] private static extern int CGPDFPageGetRotationAngle(IntPtr page);
	[DllImport(CoreGraphics)] private static extern IntPtr CGColorSpaceCreateDeviceRGB();
	[DllImport(CoreGraphics)] private static extern IntPtr CGBitmapContextCreate(IntPtr data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, IntPtr colorSpace, uint bitmapInfo);
	[DllImport(CoreGraphics)] private static extern IntPtr CGBitmapContextCreateImage(IntPtr context);
	[DllImport(CoreGraphics)] private static extern void CGContextSetRGBFillColor(IntPtr context, double r, double g, double b, double a);
	[DllImport(CoreGraphics)] private static extern void CGContextFillRect(IntPtr context, CGRect rect);
	[DllImport(CoreGraphics)] private static extern void CGContextConcatCTM(IntPtr context, CGAffineTransform transform);
	[DllImport(CoreGraphics)] private static extern void CGContextDrawPDFPage(IntPtr context, IntPtr page);

	private const uint NoneSkipLast = 5; // kCGImageAlphaNoneSkipLast

	/// <summary>
	/// The text on each page with where it sits. Run it off the UI thread: a page takes about a second. Throws
	/// <see cref="InvalidOperationException"/> when the PDF or Vision can't be used.
	/// </summary>
	public static List<EcOcrLine> Recognize(string pdfPath)
	{
		if (!IsAvailable)
		{
			throw new PlatformNotSupportedException("Text recognition needs macOS.");
		}
		try
		{
			NativeLibrary.Load(VisionPath);
			byte[] path = System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(pdfPath));
			IntPtr url = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, path, path.Length, false);
			IntPtr document = url == IntPtr.Zero ? IntPtr.Zero : CGPDFDocumentCreateWithURL(url);
			try
			{
				if (document == IntPtr.Zero || !CGPDFDocumentIsUnlocked(document))
				{
					throw new InvalidOperationException("The PDF couldn't be opened for text recognition.");
				}
				List<EcOcrLine> lines = new List<EcOcrLine>();
				nuint pages = Math.Min(CGPDFDocumentGetNumberOfPages(document), (nuint)MaxPages);
				for (nuint p = 1; p <= pages; p++)
				{
					RecognizePage(CGPDFDocumentGetPage(document, p), (int)p - 1, lines);
				}
				return lines;
			}
			finally
			{
				if (document != IntPtr.Zero)
				{
					CFRelease(document);
				}
				if (url != IntPtr.Zero)
				{
					CFRelease(url);
				}
			}
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			throw new InvalidOperationException("Text recognition isn't available on this Mac.", ex);
		}
	}

	private static void RecognizePage(IntPtr page, int index, List<EcOcrLine> lines)
	{
		if (page == IntPtr.Zero)
		{
			return;
		}
		IntPtr pool = objc_autoreleasePoolPush();
		IntPtr colorSpace = IntPtr.Zero, context = IntPtr.Zero, image = IntPtr.Zero, request = IntPtr.Zero, handler = IntPtr.Zero;
		try
		{
			CGRect box = CGPDFPageGetBoxRect(page, 0);
			bool turned = CGPDFPageGetRotationAngle(page) % 180 != 0;
			double scale = Math.Min(Scale, MaxPixels / Math.Max(1, Math.Max(box.Width, box.Height)));
			nuint width = (nuint)Math.Max(1, Math.Round((turned ? box.Height : box.Width) * scale));
			nuint height = (nuint)Math.Max(1, Math.Round((turned ? box.Width : box.Height) * scale));
			colorSpace = CGColorSpaceCreateDeviceRGB();
			context = CGBitmapContextCreate(IntPtr.Zero, width, height, 8, 0, colorSpace, NoneSkipLast);
			if (context == IntPtr.Zero)
			{
				throw new InvalidOperationException("There wasn't enough memory to draw a page.");
			}
			CGRect target = new CGRect { X = 0, Y = 0, Width = width, Height = height };
			CGContextSetRGBFillColor(context, 1, 1, 1, 1);
			CGContextFillRect(context, target);
			// The page's own origin and turn, by hand: x' = a x + c y + tx, y' = b x + d y + ty (all times the scale).
			int angle = ((CGPDFPageGetRotationAngle(page) % 360) + 360) % 360;
			double ox = -box.X, oy = -box.Y, w = box.Width, h = box.Height;
			CGAffineTransform t = angle switch
			{
				90 => new CGAffineTransform { A = 0, B = -1, C = 1, D = 0, Tx = oy, Ty = w - ox },
				180 => new CGAffineTransform { A = -1, B = 0, C = 0, D = -1, Tx = w - ox, Ty = h - oy },
				270 => new CGAffineTransform { A = 0, B = 1, C = -1, D = 0, Tx = h - oy, Ty = ox },
				_ => new CGAffineTransform { A = 1, B = 0, C = 0, D = 1, Tx = ox, Ty = oy },
			};
			CGAffineTransform fit = new CGAffineTransform { A = t.A * scale, B = t.B * scale, C = t.C * scale, D = t.D * scale, Tx = t.Tx * scale, Ty = t.Ty * scale };
			CGContextConcatCTM(context, fit);
			CGContextDrawPDFPage(context, page);
			image = CGBitmapContextCreateImage(context);

			request = Send(Send(GetClass("VNRecognizeTextRequest"), Selector("alloc")), Selector("init"));
			SendInt(request, Selector("setRecognitionLevel:"), 0); // VNRequestTextRecognitionLevelAccurate
			SendBool(request, Selector("setUsesLanguageCorrection:"), true);
			handler = SendObjects(Send(GetClass("VNImageRequestHandler"), Selector("alloc")), Selector("initWithCGImage:options:"),
				image, Send(GetClass("NSDictionary"), Selector("dictionary")));
			IntPtr error = IntPtr.Zero;
			if (!Perform(handler, Selector("performRequests:error:"), SendObject(GetClass("NSArray"), Selector("arrayWithObject:"), request), ref error))
			{
				throw new InvalidOperationException("Text recognition failed on page " + (index + 1) + ".");
			}
			IntPtr results = Send(request, Selector("results"));
			nuint count = results == IntPtr.Zero ? 0 : SendCount(results, Selector("count"));
			for (nuint i = 0; i < count; i++)
			{
				IntPtr observation = SendIndex(results, Selector("objectAtIndex:"), i);
				IntPtr candidates = SendIndex(observation, Selector("topCandidates:"), 1);
				if (candidates == IntPtr.Zero || SendCount(candidates, Selector("count")) == 0)
				{
					continue;
				}
				IntPtr text = Send(SendIndex(candidates, Selector("objectAtIndex:"), 0), Selector("string"));
				string s = text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(text, Selector("UTF8String")));
				if (!string.IsNullOrWhiteSpace(s))
				{
					CGRect b = BoundingBox(observation);
					lines.Add(new EcOcrLine(index, s, b.X, b.Y, b.Width, b.Height));
				}
			}
		}
		finally
		{
			Release(handler);
			Release(request);
			if (image != IntPtr.Zero)
			{
				CFRelease(image);
			}
			if (context != IntPtr.Zero)
			{
				CFRelease(context);
			}
			if (colorSpace != IntPtr.Zero)
			{
				CFRelease(colorSpace);
			}
			objc_autoreleasePoolPop(pool);
		}
	}

	private static CGRect BoundingBox(IntPtr observation)
	{
		if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
		{
			return SendRect(observation, Selector("boundingBox"));
		}
		SendRectStret(out CGRect r, observation, Selector("boundingBox"));
		return r;
	}

	private static void Release(IntPtr obj)
	{
		if (obj != IntPtr.Zero)
		{
			Send(obj, Selector("release"));
		}
	}
}
