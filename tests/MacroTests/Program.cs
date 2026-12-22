using WidgetDesk.Services;

// Gives you a few seconds to focus a text editor, then sends Ctrl+C.
Console.WriteLine("Sending CTRL+C in 5 seconds...");
Thread.Sleep(5000);
MacroService.Execute("CTRL+C");
Console.WriteLine("sent");
return 0;
