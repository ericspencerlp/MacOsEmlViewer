using Foundation;
using ObjCRuntime;
using UIKit;

namespace MyEmlViewer;

public class Program
{
	// This is the main entry point of the application.
	static void Main(string[] args)
	{
		// Mac Catalyst tooltips are shown by AppKit, which waits about a second by default. Registered (not written)
		// defaults apply to this process only and don't change the user's global setting. Value in milliseconds.
		NSUserDefaults.StandardUserDefaults.RegisterDefaults(new NSDictionary("NSInitialToolTipDelay", 250));


		// if you want to use a different Application Delegate class from "AppDelegate"
		// you can specify it here.
		UIApplication.Main(args, null, typeof(AppDelegate));
	}
}
