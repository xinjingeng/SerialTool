param([string]$DataDir="",[string]$Zip="$PSScriptRoot\SerialTool-portable.zip")
$ErrorActionPreference='Stop'
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
public static class SerialArtwork {
    static Bitmap Draw(int n) {
        var b=new Bitmap(n,n);
        using(var g=Graphics.FromImage(b))
        using(var path=new GraphicsPath())
        using(var fill=new LinearGradientBrush(new Rectangle(0,0,256,256),Color.FromArgb(34,108,220),Color.FromArgb(16,29,83),65f))
        using(var pen=new Pen(Color.White,21))
        using(var mint=new SolidBrush(Color.FromArgb(72,250,207))) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(n/256f,n/256f);
            path.AddArc(6,6,100,100,180,90); path.AddArc(150,6,100,100,270,90);
            path.AddArc(150,150,100,100,0,90); path.AddArc(6,150,100,100,90,90);
            path.CloseFigure(); g.FillPath(fill,path);
            pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
            g.DrawLines(pen,new Point[]{new Point(60,66),new Point(115,119),new Point(60,172)});
            pen.Color=mint.Color;
            g.DrawLine(pen,131,176,196,176);
            if(n>=24) for(int i=0;i<3;i++) g.FillEllipse(mint,143+i*24,58,14,14);
        }
        return b;
    }
    public static void Save(string file) {
        int[] sizes={16,20,24,32,40,48,64,128,256};
        using(var w=new BinaryWriter(File.Create(file))) {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            foreach(int n in sizes) {
                int length=40+n*(4*n+4*((n+31)/32));
                w.Write((byte)n);w.Write((byte)n);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);w.Write(length);w.Write(offset);offset+=length;
            }
            foreach(int n in sizes) using(var b=Draw(n)) {
                w.Write(40);w.Write(n);w.Write(n*2);w.Write((short)1);w.Write((short)32);
                w.Write(new byte[24]);
                var mask=new byte[n*4*((n+31)/32)];
                for(int y=n-1;y>=0;y--) for(int x=0;x<n;x++) {
                    var c=b.GetPixel(x,y);w.Write(c.ToArgb());
                    if(c.A==0) mask[(n-1-y)*4*((n+31)/32)+x/8]|=(byte)(128>>(x%8));
                }
                w.Write(mask);
            }
        }
    }
}
"@
[SerialArtwork]::Save("$PSScriptRoot\SerialTool.ico")
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ "/win32manifest:$PSScriptRoot\app.manifest" /utf8output "/win32icon:$PSScriptRoot\SerialTool.ico" "/out:$PSScriptRoot\SerialTool.exe" /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "$PSScriptRoot\*.cs"
if($LASTEXITCODE){throw 'Build failed'}
$stage=Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$folder=New-Item -ItemType Directory -Path "$stage\SerialTool" -Force
Copy-Item -LiteralPath "$PSScriptRoot\SerialTool.exe" -Destination $folder.FullName
foreach($file in 'QuickCmd.txt','KeyWord.txt','config_v2.ini','commands_v3.saved'){
    if ($DataDir -and (Test-Path -LiteralPath (Join-Path $DataDir $file))) {
        Copy-Item -LiteralPath (Join-Path $DataDir $file) -Destination $folder.FullName
    }
}
@"
SerialTool 串口工作台 | Windows 便携版
完整解压到可写目录，双击 SerialTool.exe 即可运行。需 .NET Framework 4.5 或更高版本。
首次使用请核对各通道的 COM 口与波特率，打开串口后，在指令库选择目标通道发送。
配置、指令库和日志保存在程序目录。升级已有版本时只替换 EXE 可保留个人设置。
如需使用 Notepad++ 查看日志，请在电脑上安装 Notepad++。
"@ | Set-Content -Encoding UTF8 -LiteralPath "$folder\使用说明.txt"
Compress-Archive -LiteralPath $folder.FullName -DestinationPath "$stage\release.zip"
Expand-Archive -LiteralPath "$stage\release.zip" -DestinationPath "$stage\verify"
foreach($item in Get-ChildItem -LiteralPath $folder.FullName){
    if((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath "$stage\verify\SerialTool\$($item.Name)").Hash){throw 'Archive verification failed'}
}
Copy-Item -LiteralPath "$stage\release.zip" -Destination $Zip -Force
Write-Output $stage
