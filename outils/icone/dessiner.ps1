param([string]$Sortie)
# Dessin original de l'icône NettoyeurPC, en coordonnées 256 x 256, rendu à chaque taille.
# À lancer avec powershell.exe (5.1), qui tourne en STA comme WPF l'exige.
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
New-Item -ItemType Directory -Force $Sortie | Out-Null

function Pt($x, $y) { [System.Windows.Point]::new($x, $y) }

function Etoile($cx, $cy, $r) {
    # Étincelle à quatre branches, aux flancs creusés.
    $i = $r * 0.22
    $g = [System.Windows.Media.StreamGeometry]::new()
    $c = $g.Open()
    $c.BeginFigure((Pt $cx ($cy - $r)), $true, $true)
    $c.QuadraticBezierTo((Pt ($cx + $i) ($cy - $i)), (Pt ($cx + $r) $cy), $true, $true)
    $c.QuadraticBezierTo((Pt ($cx + $i) ($cy + $i)), (Pt $cx ($cy + $r)), $true, $true)
    $c.QuadraticBezierTo((Pt ($cx - $i) ($cy + $i)), (Pt ($cx - $r) $cy), $true, $true)
    $c.QuadraticBezierTo((Pt ($cx - $i) ($cy - $i)), (Pt $cx ($cy - $r)), $true, $true)
    $c.Close()
    $g
}

$blanc = [System.Windows.Media.Brushes]::White
$fond = [System.Windows.Media.LinearGradientBrush]::new(
    [System.Windows.Media.Color]::FromRgb(0x3B, 0x7F, 0xF2),
    [System.Windows.Media.Color]::FromRgb(0x1D, 0x4C, 0xC0),
    (Pt 0 0), (Pt 1 1))
$bleuFonce = [System.Windows.Media.SolidColorBrush]::new([System.Windows.Media.Color]::FromRgb(0x1D, 0x4C, 0xC0))

foreach ($taille in 16, 24, 32, 48, 64, 128, 256) {
    $visuel = [System.Windows.Media.DrawingVisual]::new()
    $dc = $visuel.RenderOpen()
    $dc.PushTransform([System.Windows.Media.ScaleTransform]::new($taille / 256, $taille / 256))

    # Fond : carré arrondi bleu en dégradé.
    $dc.DrawRoundedRectangle($fond, $null, [System.Windows.Rect]::new(8, 8, 240, 240), 52, 52)

    # Manche du balai, en diagonale depuis le coin haut droit.
    $manche = [System.Windows.Media.Pen]::new($blanc, 18)
    $manche.StartLineCap = 'Round'; $manche.EndLineCap = 'Round'
    $dc.DrawLine($manche, (Pt 192 64), (Pt 128 128))

    # Tête du balai : un éventail qui s'ouvre vers le bas à gauche.
    $tete = [System.Windows.Media.StreamGeometry]::new()
    $c = $tete.Open()
    $c.BeginFigure((Pt 108 124), $true, $true)
    $c.LineTo((Pt 132 148), $true, $true)
    $c.LineTo((Pt 110 212), $true, $true)
    $c.QuadraticBezierTo((Pt 66 204), (Pt 44 156), $true, $true)
    $c.Close()
    $dc.DrawGeometry($blanc, $null, $tete)

    # Ligature entre le manche et la tête.
    $ligature = [System.Windows.Media.Pen]::new($blanc, 14)
    $ligature.StartLineCap = 'Round'; $ligature.EndLineCap = 'Round'
    $dc.DrawLine($ligature, (Pt 104 120), (Pt 136 152))

    # Brins : des fentes bleues qui ouvrent le bord inférieur, sauf aux petites tailles.
    if ($taille -ge 48) {
        $brin = [System.Windows.Media.Pen]::new($fond, 6)
        $brin.StartLineCap = 'Round'; $brin.EndLineCap = 'Flat'
        $dc.DrawLine($brin, (Pt 104 152), (Pt 66 194))
        $dc.DrawLine($brin, (Pt 118 162), (Pt 86 206))
        $dc.DrawLine($brin, (Pt 94 142), (Pt 52 178))
    }

    # Étincelles : la propreté obtenue.
    $dc.DrawGeometry($blanc, $null, (Etoile 76 74 30))
    if ($taille -ge 32) { $dc.DrawGeometry($blanc, $null, (Etoile 194 182 18)) }

    $dc.Pop()
    $dc.Close()

    $image = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($taille, $taille, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($visuel)
    $encodeur = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encodeur.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($image))
    $flux = [System.IO.File]::Create((Join-Path $Sortie "icone-$taille.png"))
    $encodeur.Save($flux)
    $flux.Dispose()
}
"ok"
