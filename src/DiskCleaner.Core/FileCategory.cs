namespace DiskCleaner.Core;

/// <summary>Тип содержимого: по нему раскрашивается карта и считается состав папки.</summary>
public enum FileCategory
{
    Video,
    Images,
    Audio,
    Documents,
    Archives,
    Programs,
    Code,
    System,
    Other,
}

public static class FileCategories
{
    public const int Count = 9;

    public static readonly FileCategory[] All = Enum.GetValues<FileCategory>();

    public static string DisplayName(FileCategory category) => category switch
    {
        FileCategory.Video => "Видео",
        FileCategory.Images => "Изображения",
        FileCategory.Audio => "Музыка и звук",
        FileCategory.Documents => "Документы",
        FileCategory.Archives => "Архивы и образы",
        FileCategory.Programs => "Программы",
        FileCategory.Code => "Код и разработка",
        FileCategory.System => "Системное и кэш",
        _ => "Прочее",
    };

    private static readonly Dictionary<string, FileCategory> ByExtension = Build();

    private static readonly HashSet<string> SystemFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "dumpstack.log", "memory.dmp",
    };

    private static Dictionary<string, FileCategory> Build()
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        void Add(FileCategory c, string list)
        {
            foreach (var ext in list.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                map["." + ext] = c;
        }

        Add(FileCategory.Video, "mp4 mkv avi mov wmv flv webm m4v mpg mpeg m2ts mts ts vob 3gp ogv");
        Add(FileCategory.Images, "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 cr3 nef arw dng psd ai svg ico tga exr hdr avif");
        Add(FileCategory.Audio, "mp3 wav flac aac ogg oga m4a wma opus aiff aif mid midi ape alac");
        Add(FileCategory.Documents, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt md epub fb2 djvu csv one pst ost msg eml");
        Add(FileCategory.Archives, "zip rar 7z tar gz tgz bz2 xz zst iso img vhd vhdx vmdk vdi qcow2 wim esd cab dmg");
        Add(FileCategory.Programs, "exe dll so dylib msi msix appx appxbundle sys drv ocx cpl scr bin pak ucas utoc vpk bundle assets resources");
        Add(FileCategory.Code, "cs c cpp h hpp js mjs ts tsx jsx py java kt go rs rb php swift json xml yaml yml toml sln csproj pdb obj o lib a class jar whl nupkg map wasm ipynb sql db sqlite");
        Add(FileCategory.System, "tmp temp log etl evtx dmp mdmp cache old bak blf regtrans-ms dat ini cfg lock crdownload part");
        return map;
    }

    public static FileCategory Classify(string fileName)
    {
        if (SystemFileNames.Contains(fileName))
            return FileCategory.System;
        var ext = Path.GetExtension(fileName);
        if (ext.Length == 0)
            return FileCategory.Other;
        return ByExtension.TryGetValue(ext, out var c) ? c : FileCategory.Other;
    }
}
