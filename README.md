# Image Converter (PngtoWebp) · v1.1.0

Conversor de imágenes offline en .NET 8 con GUI WinForms para Windows y CLI multiplataforma.

| Entrada | Salida |
|---|---|
| PNG, JPG/JPEG, BMP, HEIC/HEIF, WebP | WebP (predeterminado), PNG, JPG, SVG |

## GUI
1. Abrir PngtoWebp.exe y agregar o arrastrar varios archivos.
2. Elegir WebP, PNG, JPG o SVG en Formato de salida.
3. Ajustar calidad (0–100, por defecto 80) para WebP o JPG; lossless solo para WebP.
4. Elegir carpeta de salida o guardar junto al original.
5. Pulsar Convertir archivos. No hay conversión automática.

La GUI informa el resultado por archivo, permite cancelar y conserva los originales. Una salida que coincide con un original del lote se omite incluso con sobrescritura habilitada. Si varias entradas tienen el mismo nombre base, sus destinos pueden coincidir: por defecto se omiten salidas existentes; con sobrescritura habilitada, prevalece la última conversión (salvo originales protegidos).

## HEIC/HEIF
Magick.NET (Q8) decodifica la imagen principal del contenedor mediante libheif, aplica AutoOrient y normaliza a sRGB cuando es posible, antes de transferir los píxeles a SkiaSharp. No se requiere instalar extensiones HEIF/HEVC de Windows para los formatos soportados por la biblioteca. La salida conserva dimensiones de la imagen orientada, pero no conserva EXIF, imágenes auxiliares, mapas de profundidad ni HDR de alta profundidad: es una salida raster SDR de 8 bits. No incluye tone mapping HDR especializado. El soporte depende de los codecs nativos disponibles. PNG y WebP lossless conservan los píxeles decodificados; JPG compone transparencia sobre blanco y usa compresión con pérdida.

SVG sigue siendo un documento autocontenido con raster PNG embebido en Base64: no vectoriza contornos y puede aumentar el tamaño. El procesamiento se realiza localmente.

## Compilar y ejecutar
Abrir PngtoWebp.sln en Visual Studio, elegir PngtoWebp.Gui como proyecto de inicio y ejecutar.

```bash
dotnet restore PngtoWebp.sln
dotnet build PngtoWebp.sln -c Release
dotnet publish src/PngtoWebp.Gui/PngtoWebp.Gui.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish/win-x64
```

GitHub Actions publica el artifact PngtoWebp-Windows-x64. El ejecutable incluye icono propio y versión de archivo 1.1.0.

## CLI

```bash
dotnet run --project src/PngtoWebp.Cli -- IMG_1024.heic --format jpg --quality 95
dotnet run --project src/PngtoWebp.Cli -- IMG_1024.heif --format png
dotnet run --project src/PngtoWebp.Cli -- ./imagenes --format webp --recursive --quality 85
dotnet run --project src/PngtoWebp.Cli -- logo.png --format svg
dotnet run --project src/PngtoWebp.Cli -- --version
```

| Opción | Descripción |
|---|---|
| `--format webp/png/jpg/jpeg/svg` | Formato de salida (WebP por defecto). |
| `-o, --output <dir>` | Directorio de salida. |
| `-q, --quality <0-100>` | Calidad WebP o JPG (80 por defecto). |
| `--lossless` | WebP sin pérdida; solo aplica a WebP. |
| `-r, --recursive` | Procesa subdirectorios. |
| `-f, --overwrite` | Reemplaza salidas existentes, nunca originales del lote. |
| `-h, --help` | Ayuda. |
| `--version` | Versión. |

## Arquitectura y dependencias

- Core: motor compartido, SkiaSharp para formatos raster y Magick.NET para HEIC/HEIF.
- GUI: WinForms, selección múltiple, progreso, cancelación y selector de formato.
- CLI: mismas opciones de conversión.
- CI: smoke tests de archivos reales y publicación Windows x64.
- Versión centralizada en Directory.Build.props.

[SkiaSharp](https://github.com/mono/SkiaSharp) (MIT), [Magick.NET](https://github.com/dlemstra/Magick.NET) (Apache-2.0) y sus componentes nativos. Revisar licencias de dependencias nativas y posibles obligaciones de patentes HEVC según jurisdicción antes de redistribuir comercialmente.
