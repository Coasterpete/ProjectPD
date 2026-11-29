using PD.Platform;
using PD.Platform.Windows;
using PD.Samples.Windowing;

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
WindowingApplication.Run(backend);
