using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public static class Serializer
{
    public static byte[] Serialize(PlayerDTO dto)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(dto.playerName);
        writer.Write(dto.playerRole ?? "");

        return stream.ToArray();
    }

    public static PlayerDTO DeserializePlayerDTO(byte[] data)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        PlayerDTO dto = new PlayerDTO();

        dto.playerName = reader.ReadString();
        dto.playerRole = reader.ReadString();

        return dto;
    }

    public static byte[] Serialize(PlayerDTO2 dto)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(dto.playerName);
        writer.Write(dto.playerRole ?? "");

        return stream.ToArray();
    }

    public static PlayerDTO2 DeserializePlayerDTO2(byte[] data)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        PlayerDTO2 dto = new PlayerDTO2();

        dto.playerName = reader.ReadString();
        dto.playerRole = reader.ReadString();

        return dto;
    }

    public static byte[] ToJson(PlayerDTO2 dto)
    {
        return Encoding.UTF8.GetBytes(JsonUtility.ToJson(dto));
    }

    public static PlayerDTO2 FromJson(byte[] data)
    {
        return JsonUtility.FromJson<PlayerDTO2>(Encoding.UTF8.GetString(data));
    }

    public static string ToHex(byte[] data)
    {
        if (data == null) return "(null)";
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("X2"));
        }
        return sb.ToString();
    }

    public static byte[] SerializeTransform(int objectId, Vector3 pos)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(objectId);
        writer.Write(pos.x);
        writer.Write(pos.y);
        writer.Write(pos.z);

        return stream.ToArray();
    }

    public static void DeserializeTransform(byte[] data, out int objectId, out Vector3 pos)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        objectId = reader.ReadInt32();
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();
        pos = new Vector3(x, y, z);
    }

    public static byte[] SerializeTransformWithInput(int objectId, Vector3 pos, float rotY, int inputNumber)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(objectId);
        writer.Write(pos.x);
        writer.Write(pos.y);
        writer.Write(pos.z);
        writer.Write(rotY);
        writer.Write(inputNumber);

        return stream.ToArray();
    }

    public static void DeserializeTransformWithInput(byte[] data, out int objectId, out Vector3 pos, out float rotY, out int inputNumber)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        objectId = reader.ReadInt32();
        pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        rotY = reader.ReadSingle();
        inputNumber = reader.ReadInt32();
    }

    public static byte[] SerializeShoot(int objectId, Vector3 pos, Vector3 dir, float tick = -1f)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(objectId);
        writer.Write(pos.x); writer.Write(pos.y); writer.Write(pos.z);
        writer.Write(dir.x); writer.Write(dir.y); writer.Write(dir.z);
        writer.Write(tick);

        return stream.ToArray();
    }

    public static void DeserializeShoot(byte[] data, out int objectId, out Vector3 pos, out Vector3 dir, out float tick)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        objectId = reader.ReadInt32();
        pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        dir = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        tick = reader.BaseStream.Position + 4 <= reader.BaseStream.Length ? reader.ReadSingle() : -1f;
    }

    public static void DeserializeShoot(byte[] data, out int objectId, out Vector3 pos, out Vector3 dir)
    {
        float ignored;
        DeserializeShoot(data, out objectId, out pos, out dir, out ignored);
    }

    public static byte[] SerializeInput(int objectId, int inputNumber, float x, float z, float yaw, bool jump)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(objectId);
        writer.Write(inputNumber);
        writer.Write(x);
        writer.Write(z);
        writer.Write(yaw);
        writer.Write(jump);

        return stream.ToArray();
    }

    public static void DeserializeInput(byte[] data, out int objectId, out int inputNumber, out float x, out float z, out float yaw, out bool jump)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        objectId = reader.ReadInt32();
        inputNumber = reader.ReadInt32();
        x = reader.ReadSingle();
        z = reader.ReadSingle();
        yaw = reader.ReadSingle();
        jump = reader.ReadBoolean();
    }

    public static byte[] SerializeInputs(int objectId, IList<Delivery3.PlayerInput> inputs)
    {
        MemoryStream stream = new MemoryStream();
        BinaryWriter writer = new BinaryWriter(stream);

        writer.Write(objectId);
        int count = inputs != null ? inputs.Count : 0;
        writer.Write(count);

        for (int i = 0; i < count; i++)
        {
            Delivery3.PlayerInput inp = inputs[i];
            writer.Write(inp.number);
            writer.Write(inp.x);
            writer.Write(inp.z);
            writer.Write(inp.yaw);
            writer.Write(inp.jump);
        }

        return stream.ToArray();
    }

    public static void DeserializeInputs(byte[] data, out int objectId, out Delivery3.PlayerInput[] inputs)
    {
        BinaryReader reader = new BinaryReader(new MemoryStream(data));
        objectId = reader.ReadInt32();
        int count = reader.ReadInt32();

        if (count < 0 || count > 128)
            throw new InvalidDataException("Invalid input count: " + count);

        inputs = new Delivery3.PlayerInput[count];
        for (int i = 0; i < count; i++)
        {
            inputs[i] = new Delivery3.PlayerInput
            {
                number = reader.ReadInt32(),
                x = reader.ReadSingle(),
                z = reader.ReadSingle(),
                yaw = reader.ReadSingle(),
                jump = reader.ReadBoolean()
            };
        }
    }
}