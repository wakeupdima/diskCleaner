namespace DiskCleaner.Core;

public enum NodeKind
{
    File,
    Directory,
    /// <summary>Свободное место на диске (виртуальный узел).</summary>
    FreeSpace,
    /// <summary>Занято, но не видно при обходе: нет доступа, служебные области ФС (виртуальный узел).</summary>
    Unaccounted,
    /// <summary>Много мелких элементов, сгруппированных для отрисовки (виртуальный узел).</summary>
    Aggregate,
}

/// <summary>Элемент дерева файловой системы с посчитанным размером.</summary>
public sealed class FileNode
{
    private static readonly List<FileNode> NoChildren = new(0);

    public FileNode(string name, NodeKind kind, FileNode? parent = null)
    {
        Name = name;
        Kind = kind;
        Parent = parent;
        if (kind == NodeKind.Directory)
        {
            Children = new List<FileNode>();
            CategorySizes = new long[FileCategories.Count];
        }
        else
        {
            Children = NoChildren;
        }
    }

    public string Name { get; }
    public NodeKind Kind { get; }
    public FileNode? Parent { get; internal set; }
    public long Size { get; internal set; }

    /// <summary>Тип файла. Для папки — тип, занимающий в ней больше всего места.</summary>
    public FileCategory Category { get; internal set; } = FileCategory.Other;

    /// <summary>Дочерние элементы, отсортированные по убыванию размера.</summary>
    public List<FileNode> Children { get; }

    /// <summary>Размер по типам (только для папок).</summary>
    public long[]? CategorySizes { get; }

    public long FileCount { get; internal set; }
    public long DirectoryCount { get; internal set; }

    /// <summary>В папке были элементы, к которым нет доступа.</summary>
    public bool HasInaccessibleItems { get; internal set; }

    public bool IsDirectory => Kind == NodeKind.Directory;
    public bool IsVirtual => Kind is NodeKind.FreeSpace or NodeKind.Unaccounted or NodeKind.Aggregate;

    /// <summary>Сколько элементов объединено в узле-группе.</summary>
    public int AggregatedCount { get; init; }

    public string FullPath
    {
        get
        {
            if (Parent is null)
                return Name;
            if (IsVirtual)
                return Parent.FullPath;
            return Path.Combine(Parent.FullPath, Name);
        }
    }

    public static FileNode CreateFile(string name, long size, FileNode? parent = null) =>
        new(name, NodeKind.File, parent) { Size = size, Category = FileCategories.Classify(name), FileCount = 1 };

    public static FileNode CreateVirtual(string name, NodeKind kind, long size, int aggregatedCount = 0) =>
        new(name, kind) { Size = size, AggregatedCount = aggregatedCount };

    /// <summary>
    /// Группа мелких элементов папки для отрисовки. Знает родителя, но в его <see cref="Children"/> не входит.
    /// </summary>
    public static FileNode CreateAggregate(FileNode parent, int count, long size) =>
        new($"Ещё {count:N0} элементов", NodeKind.Aggregate, parent) { Size = size, AggregatedCount = count };

    public void AddChild(FileNode child)
    {
        if (!IsDirectory)
            throw new InvalidOperationException("Только папка может содержать элементы.");
        child.Parent = this;
        Children.Add(child);
    }

    /// <summary>Пересчитывает размер, счётчики и состав по типам из дочерних элементов и сортирует их.</summary>
    public void RecomputeFromChildren()
    {
        if (!IsDirectory)
            return;
        long size = 0, files = 0, dirs = 0;
        Array.Clear(CategorySizes!);
        foreach (var child in Children)
        {
            size += child.Size;
            switch (child.Kind)
            {
                case NodeKind.File:
                    files++;
                    CategorySizes![(int)child.Category] += child.Size;
                    break;
                case NodeKind.Directory:
                    files += child.FileCount;
                    dirs += child.DirectoryCount + 1;
                    for (int i = 0; i < FileCategories.Count; i++)
                        CategorySizes![i] += child.CategorySizes![i];
                    break;
            }
        }
        Size = size;
        FileCount = files;
        DirectoryCount = dirs;
        Category = DominantCategory(CategorySizes!);
        Children.Sort(static (a, b) => b.Size.CompareTo(a.Size));
    }

    /// <summary>
    /// Сколько занимает элемент с учётом фильтра по типу: для папки — файлы этого типа внутри неё,
    /// для файла — его размер, если он этого типа. Без фильтра — полный размер.
    /// </summary>
    public long SizeOf(FileCategory? category)
    {
        if (category is not { } c)
            return Size;
        return Kind switch
        {
            NodeKind.File => Category == c ? Size : 0,
            NodeKind.Directory => CategorySizes![(int)c],
            _ => 0,
        };
    }

    /// <summary>Самые большие файлы внутри элемента (на любой глубине), по убыванию размера.</summary>
    public List<FileNode> LargestFiles(FileCategory? category, int count)
    {
        var heap = new PriorityQueue<FileNode, long>();
        var stack = new Stack<FileNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.Kind == NodeKind.File)
            {
                if (category is { } c && node.Category != c)
                    continue;
                if (heap.Count < count)
                    heap.Enqueue(node, node.Size);
                else if (heap.TryPeek(out _, out long smallest) && node.Size > smallest)
                    heap.EnqueueDequeue(node, node.Size);
            }
            else if (node.Kind == NodeKind.Directory && node.SizeOf(category) > 0)
            {
                foreach (var child in node.Children)
                    stack.Push(child);
            }
        }

        var result = new List<FileNode>(heap.Count);
        while (heap.Count > 0)
            result.Add(heap.Dequeue());
        result.Reverse();
        return result;
    }

    /// <summary>Удаляет элемент из родителя и пересчитывает размеры вверх по дереву.</summary>
    public void Detach()
    {
        var parent = Parent;
        if (parent is null)
            return;
        parent.Children.Remove(this);
        Parent = null;
        for (var p = parent; p is not null; p = p.Parent)
            p.RecomputeFromChildren();
    }

    public IEnumerable<FileNode> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent)
            yield return p;
    }

    private static FileCategory DominantCategory(long[] sizes)
    {
        int best = (int)FileCategory.Other;
        long bestSize = -1;
        for (int i = 0; i < sizes.Length; i++)
        {
            if (sizes[i] > bestSize)
            {
                bestSize = sizes[i];
                best = i;
            }
        }
        return (FileCategory)best;
    }

    public override string ToString() => $"{Name} ({SizeFormatter.Format(Size)})";
}
