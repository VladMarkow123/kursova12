namespace Khronika.Domain;

public static class VectorMath
{
    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Vector dimensions differ.");
        var sum = 0f;
        var i = 0;
        var width = System.Numerics.Vector<float>.Count;
        if (System.Numerics.Vector.IsHardwareAccelerated && a.Length >= width)
        {
            var acc = System.Numerics.Vector<float>.Zero;
            for (; i <= a.Length - width; i += width)
                acc += new System.Numerics.Vector<float>(a[i..]) * new System.Numerics.Vector<float>(b[i..]);
            sum = System.Numerics.Vector.Sum(acc);
        }
        for (; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    public static float Norm(ReadOnlySpan<float> v) => MathF.Sqrt(Dot(v, v));

    /// <summary>Косинусна схожість; 0 для нульових векторів.</summary>
    public static float Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var na = Norm(a);
        var nb = Norm(b);
        return na == 0 || nb == 0 ? 0 : Dot(a, b) / (na * nb);
    }

    public static float[] Normalize(ReadOnlySpan<float> v)
    {
        var result = v.ToArray();
        var n = Norm(v);
        if (n == 0) return result;
        for (var i = 0; i < result.Length; i++) result[i] /= n;
        return result;
    }

    /// <summary>Нормалізоване середнє (центроїд у косинусному просторі).</summary>
    public static float[] Centroid(IReadOnlyList<float[]> vectors)
    {
        if (vectors.Count == 0) throw new ArgumentException("No vectors.", nameof(vectors));
        var sum = new float[vectors[0].Length];
        foreach (var v in vectors)
            for (var i = 0; i < sum.Length; i++) sum[i] += v[i];
        return Normalize(sum);
    }
}
