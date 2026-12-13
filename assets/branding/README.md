# PDV Studio branding

`PDV_STUDIO_LOGO1.png` is the unmodified temporary master. Keep the older `PDDesigner.*` files for the retired native build.

To replace the artwork, keep the new square PNG here and run the following from the checkout in Windows PowerShell, substituting its filename.

```powershell
.\assets\branding\Build-Icons.ps1 -Source .\assets\branding\PDV_STUDIO_LOGO1.png
```

Review both generated files and rebuild PD.Designer.App. The names stay fixed so no application code changes are needed.

* `PDVStudio.ico` supplies the Windows executable icon at 16, 24, 32, 48, 64, 128 and 256 pixels.
* `PDVStudio.png` is the 256-pixel frame embedded for Avalonia windows, Welcome and About.

For future installers, use `Branding/PDVStudio.ico` and `Branding/PDVStudio.png` from the publish directory. Name shortcuts **PDV Studio**, target the installed `PD.Designer.App.exe` and use icon index 0 from that executable. No source checkout is required. These assets belong to the editor only.
