# Use the same vector as the WPF header for Explorer and the taskbar.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
$stream = [IO.File]::OpenRead("$PSScriptRoot\Window.xaml")
try { $view = [Windows.Markup.XamlReader]::Load($stream) }
finally { $stream.Dispose() }
try {
    $sizes = @(16,24,32,48,64,128,256)
    $layers = @()
    $icon = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\..\policy-build\PactLock.ico"))
    try {
        $icon.Write([uint16]0)
        $icon.Write([uint16]1)
        $icon.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        foreach ($size in $sizes) {
            $visual = New-Object Windows.Media.DrawingVisual
            $drawing = $visual.RenderOpen()
            $drawing.DrawImage($view.FindResource('Brand'),[Windows.Rect]::new(0,0,$size,$size))
            $drawing.Close()
            $image = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
            $image.Render($visual)
            $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
            $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
            $memory = New-Object IO.MemoryStream
            $png.Save($memory)
            $layers += ,$memory.ToArray()
            $icon.Write([byte]($size % 256))
            $icon.Write([byte]($size % 256))
            $icon.Write([uint16]0)
            $icon.Write([uint16]1)
            $icon.Write([uint16]32)
            $icon.Write([uint32]$memory.Length)
            $icon.Write([uint32]$offset)
            $offset += $memory.Length
            $memory.Dispose()
        }
        foreach ($layer in $layers) { $icon.Write([byte[]]$layer) }
    } finally { $icon.Dispose() }
} finally { $view.Close() }
