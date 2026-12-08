using System.Text;
using ImageMagick;
using SkiaSharp;

namespace PngtoWebp.Core;

/// <summary>
/// Servicio reutilizable para convertir imágenes raster a WebP, PNG, JPG o SVG.
/// </summary>
public sealed class ImageConverterService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".heic",
        ".heif",
        ".webp"
    };

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path));

    public Task<BatchConversionResult> ConvertAsync(
        string inputPath,
        ConversionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        cancellationToken.ThrowIfCancellationRequested();

        options ??= new ConversionOptions();
        options.Validate();

        var fullInputPath = Path.GetFullPath(inputPath);

        if (File.Exists(fullInputPath))
        {
            if (!IsSupported(fullInputPath))
            {
                throw new NotSupportedException(
                    $"Formato no soportado: '{Path.GetExtension(fullInputPath)}'. Formatos permitidos: PNG, JPG/JPEG, BMP, HEIC/HEIF y WebP.");
            }

            var outputPath = BuildSingleFileOutputPath(fullInputPath, options);
            var result = ConvertFile(fullInputPath, outputPath, options, cancellationToken);
            return Task.FromResult(new BatchConversionResult(new[] { result }));
        }

        if (Directory.Exists(fullInputPath))
        {
            return Task.FromResult(ConvertDirectory(fullInputPath, options, cancellationToken));
        }

        throw new FileNotFoundException($"No existe el archivo o directorio de entrada: {fullInputPath}", fullInputPath);
    }

    private static BatchConversionResult ConvertDirectory(
        string inputDirectory,
        ConversionOptions options,
        CancellationToken cancellationToken)
    {
        var outputRoot = string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? Path.Combine(inputDirectory, GetDefaultOutputDirectoryName(options.Format))
            : Path.GetFullPath(options.OutputDirectory);

        Directory.CreateDirectory(outputRoot);

        var searchOption = options.Recursive
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;

        var outputIsChildDirectory =
            !PathsEqual(inputDirectory, outputRoot) &&
            IsInsideDirectory(outputRoot, inputDirectory);

        var files = Directory
            .EnumerateFiles(inputDirectory, "*", searchOption)
            .Where(IsSupported)
            .Where(path => !outputIsChildDirectory || !IsInsideDirectory(path, outputRoot))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var protectedPaths = new HashSet<string>(
            files.Select(Path.GetFullPath),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (options.ProtectedInputPaths is not null)
        {
            protectedPaths.UnionWith(options.ProtectedInputPaths);
        }

        options = options with { ProtectedInputPaths = protectedPaths };
        var results = new List<ConversionResult>(files.Length);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(inputDirectory, file);
            var relativeDirectory = Path.GetDirectoryName(relativePath);
            var targetDirectory = string.IsNullOrEmpty(relativeDirectory)
                ? outputRoot
                : Path.Combine(outputRoot, relativeDirectory);

            var outputPath = Path.Combine(
                targetDirectory,
                $"{Path.GetFileNameWithoutExtension(file)}{GetOutputExtension(options.Format)}");

            results.Add(ConvertFile(file, outputPath, options, cancellationToken));
        }

        return new BatchConversionResult(results);
    }

    private static ConversionResult ConvertFile(
        string inputPath,
        string outputPath,
        ConversionOptions options,
        CancellationToken cancellationToken)
    {
        var sourceBytes = new FileInfo(inputPath).Length;

        if (PathsEqual(inputPath, outputPath) ||
            options.ProtectedInputPaths?.Contains(Path.GetFullPath(outputPath)) == true)
        {
            return new ConversionResult(
                inputPath, outputPath, ConversionStatus.Skipped, sourceBytes, 0,
                "La salida coincide con un archivo original protegido.");
        }

        if (File.Exists(outputPath) && !options.Overwrite)
        {
            return new ConversionResult(
                inputPath,
                outputPath,
                ConversionStatus.Skipped,
                sourceBytes,
                new FileInfo(outputPath).Length,
                "El archivo de salida ya existe. Active la opción de sobrescritura para reemplazarlo.");
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new InvalidOperationException($"No se pudo determinar el directorio de salida para '{outputPath}'.");
        }

        Directory.CreateDirectory(outputDirectory);

        var tempPath = Path.Combine(
            outputDirectory,
            $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var bitmap = DecodeImage(inputPath);
            cancellationToken.ThrowIfCancellationRequested();

            switch (options.Format)
            {
                case OutputFormat.Webp:
                    WriteWebp(bitmap, tempPath, options);
                    break;

                case OutputFormat.Svg:
                    WriteSvg(bitmap, tempPath);
                    break;

                case OutputFormat.Png:
                    WriteRaster(bitmap, tempPath, SKEncodedImageFormat.Png, 100);
                    break;

                case OutputFormat.Jpg:
                    WriteJpeg(bitmap, tempPath, options.Quality);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(options.Format), options.Format, "Formato de salida no soportado.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(tempPath, outputPath, options.Overwrite);

            var outputBytes = new FileInfo(outputPath).Length;
            return new ConversionResult(
                inputPath,
                outputPath,
                ConversionStatus.Success,
                sourceBytes,
                outputBytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ConversionResult(
                inputPath,
                outputPath,
                ConversionStatus.Failed,
                sourceBytes,
                0,
                ex.Message);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Si el sistema operativo mantiene un handle abierto, no se oculta el resultado principal.
                }
            }
        }
    }

    private static SKBitmap DecodeImage(string inputPath)
    {
        var extension = Path.GetExtension(inputPath);
        if (extension.Equals(".heic", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".heif", StringComparison.OrdinalIgnoreCase))
        {
            var settings = new MagickReadSettings { Format = MagickFormat.Heic };
            settings.SetDefine(MagickFormat.Heic, "primary-image", "true");
            using var image = new MagickImage(inputPath, settings);
            image.AutoOrient();
            if (image.GetColorProfile() is not null)
            {
                image.TransformColorSpace(ColorProfiles.SRGB);
            }
            else
            {
                image.ColorSpace = ColorSpace.sRGB;
            }

            image.Strip();
            using var stream = new MemoryStream();
            image.Write(stream, MagickFormat.Png);
            stream.Position = 0;
            return SKBitmap.Decode(stream)
                ?? throw new InvalidDataException("No se pudo decodificar la imagen HEIC/HEIF.");
        }

        return SKBitmap.Decode(inputPath)
            ?? throw new InvalidDataException($"No se pudo decodificar la imagen '{inputPath}'.");
    }

    private static void WriteRaster(SKBitmap bitmap, string tempPath, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"El encoder {format} no pudo procesar la imagen.");
        using var outputStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        data.SaveTo(outputStream);
        outputStream.Flush(flushToDisk: true);
    }

    private static void WriteJpeg(SKBitmap bitmap, string tempPath, int quality)
    {
        // JPEG no admite transparencia: componer sobre fondo blanco.
        using var opaque = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(opaque))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(bitmap, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
            canvas.Flush();
        }

        WriteRaster(opaque, tempPath, SKEncodedImageFormat.Jpeg, quality);
    }

    private static void WriteWebp(SKBitmap bitmap, string tempPath, ConversionOptions options)
    {
        using var pixmap = bitmap.PeekPixels();

        var encoderOptions = new SKWebpEncoderOptions(
            options.Lossless
                ? SKWebpEncoderCompression.Lossless
                : SKWebpEncoderCompression.Lossy,
            options.Quality);

        using var outputStream = new FileStream(
            tempPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);

        if (!SKWebpEncoder.Encode(outputStream, pixmap, encoderOptions))
        {
            throw new InvalidOperationException("El encoder WebP no pudo procesar la imagen.");
        }

        outputStream.Flush(flushToDisk: true);
    }

    private static void WriteSvg(SKBitmap bitmap, string tempPath)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var pngData = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("No se pudo preparar la imagen raster para incluirla en el SVG.");

        var base64 = Convert.ToBase64String(pngData.ToArray());
        var width = bitmap.Width;
        var height = bitmap.Height;

        var svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">
              <image width="{width}" height="{height}" preserveAspectRatio="none" href="data:image/png;base64,{base64}" />
            </svg>
            """;

        File.WriteAllText(tempPath, svg, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string BuildSingleFileOutputPath(string inputPath, ConversionOptions options)
    {
        var targetDirectory = string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? Path.GetDirectoryName(inputPath)
            : Path.GetFullPath(options.OutputDirectory);

        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            throw new InvalidOperationException($"No se pudo determinar el directorio de salida para '{inputPath}'.");
        }

        return Path.Combine(
            targetDirectory,
            $"{Path.GetFileNameWithoutExtension(inputPath)}{GetOutputExtension(options.Format)}");
    }

    private static string GetOutputExtension(OutputFormat format) =>
        format switch
        {
            OutputFormat.Webp => ".webp",
            OutputFormat.Svg => ".svg",
            OutputFormat.Png => ".png",
            OutputFormat.Jpg => ".jpg",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Formato de salida no soportado.")
        };

    private static string GetDefaultOutputDirectoryName(OutputFormat format) =>
        format switch
        {
            OutputFormat.Webp => "webp",
            OutputFormat.Svg => "svg",
            OutputFormat.Png => "png",
            OutputFormat.Jpg => "jpg",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Formato de salida no soportado.")
        };

    private static bool IsInsideDirectory(string candidatePath, string directoryPath)
    {
        var relative = Path.GetRelativePath(
            Path.GetFullPath(directoryPath),
            Path.GetFullPath(candidatePath));

        return !Path.IsPathRooted(relative)
               && !string.Equals(relative, "..", StringComparison.Ordinal)
               && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
               && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static bool PathsEqual(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            comparison);
    }
}
