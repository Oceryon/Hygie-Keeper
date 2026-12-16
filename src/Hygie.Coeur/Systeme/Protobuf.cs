using System.Buffers.Binary;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Lit un message « Protocol Buffers » champ par champ, sans sa description : de quoi prendre dix valeurs dans une
/// réponse sans ajouter de bibliothèque. Un message abîmé lève <see cref="InvalidDataException"/>.
/// </summary>
public sealed class Protobuf
{
    private readonly Dictionary<int, List<(ulong Nombre, ReadOnlyMemory<byte> Octets)>> _champs = [];

    public Protobuf(ReadOnlyMemory<byte> message)
    {
        int i = 0;
        while (i < message.Length)
        {
            ulong cle = Varint(message.Span, ref i);
            var valeur = (cle & 7) switch
            {
                0 => (Varint(message.Span, ref i), default),
                1 => (BinaryPrimitives.ReadUInt64LittleEndian(Prendre(message, ref i, 8).Span), default),
                2 => (0ul, Prendre(message, ref i, Varint(message.Span, ref i))),
                5 => (BinaryPrimitives.ReadUInt32LittleEndian(Prendre(message, ref i, 4).Span), default),
                var genre => throw new InvalidDataException($"Champ de genre {genre} inattendu."),
            };
            int numero = (int)(cle >> 3);
            if (!_champs.TryGetValue(numero, out var liste))
                _champs[numero] = liste = [];
            liste.Add(valeur);
        }
    }

    /// <summary>Un champ absent vaut zéro : c'est ainsi que ce format économise la place.</summary>
    public ulong Nombre(int champ) => _champs.TryGetValue(champ, out var v) ? v[^1].Nombre : 0;

    public bool Vrai(int champ) => Nombre(champ) != 0;

    /// <summary>Nombre à virgule sur quatre octets.</summary>
    public float Decimal(int champ) => BitConverter.UInt32BitsToSingle((uint)Nombre(champ));

    /// <summary>Nul si le message n'a pas ce champ.</summary>
    public Protobuf? Message(int champ) => _champs.TryGetValue(champ, out var v) ? new Protobuf(v[^1].Octets) : null;

    public IEnumerable<Protobuf> Messages(int champ) => _champs.TryGetValue(champ, out var v) ? v.Select(x => new Protobuf(x.Octets)) : [];

    private static ulong Varint(ReadOnlySpan<byte> b, ref int i)
    {
        ulong valeur = 0;
        for (int decalage = 0; decalage < 64; decalage += 7)
        {
            if (i >= b.Length)
                break;
            byte octet = b[i++];
            valeur |= (ulong)(octet & 127) << decalage;
            if (octet < 128)
                return valeur;
        }
        throw new InvalidDataException("Nombre inachevé.");
    }

    private static ReadOnlyMemory<byte> Prendre(ReadOnlyMemory<byte> b, ref int i, ulong longueur)
    {
        if (longueur > (ulong)(b.Length - i))
            throw new InvalidDataException("Champ plus long que le message.");
        i += (int)longueur;
        return b.Slice(i - (int)longueur, (int)longueur);
    }
}
