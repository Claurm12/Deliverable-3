using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Delivery3
{
    public static class Messages
    {
        public static byte[] Text(string text)
        {
            MemoryStream stream = new MemoryStream();
            BinaryWriter writer = new BinaryWriter(stream);
            writer.Write((byte)MsgType.Text);
            writer.Write(text);
            return stream.ToArray();
        }

        public static byte[] Player(PlayerDTO2 dto)
        {
            byte[] body = Serializer.Serialize(dto);
            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Player;
            body.CopyTo(message, 1);
            return message;
        }

        public static byte[] Input(int objectId, PlayerInput input)
        {
            byte[] body = Serializer.SerializeInput(
                objectId,
                input.number,
                input.x,
                input.z,
                input.yaw,
                input.jump);

            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Input;
            body.CopyTo(message, 1);
            return message;
        }

        public static byte[] Input(int objectId, IList<PlayerInput> inputs)
        {
            byte[] body = Serializer.SerializeInputs(objectId, inputs);
            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Input;
            body.CopyTo(message, 1);
            return message;
        }

        public static byte[] Transform(int objectId, Vector3 pos, float rotY, int inputNumber = -1)
        {
            byte[] body = Serializer.SerializeTransformWithInput(objectId, pos, rotY, inputNumber);
            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Transform;
            body.CopyTo(message, 1);
            return message;
        }

        public static byte[] Transform(int objectId, Vector3 pos)
        {
            byte[] body = Serializer.SerializeTransform(objectId, pos);
            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Transform;
            body.CopyTo(message, 1);
            return message;
        }

        public static byte[] Shoot(int objectId, Vector3 pos, Vector3 dir, float tick = -1f)
        {
            byte[] body = Serializer.SerializeShoot(objectId, pos, dir, tick);
            byte[] message = new byte[1 + body.Length];
            message[0] = (byte)MsgType.Shoot;
            body.CopyTo(message, 1);
            return message;
        }

        public static MsgType Read(byte[] data, out string text, out PlayerDTO2 player)
        {
            text = null;
            player = new PlayerDTO2();
            if (data == null || data.Length < 1) throw new InvalidDataException("empty message");

            MsgType type = (MsgType)data[0];
            switch (type)
            {
                case MsgType.Text:
                    BinaryReader reader = new BinaryReader(new MemoryStream(data, 1, data.Length - 1));
                    text = reader.ReadString();
                    break;

                case MsgType.Player:
                    byte[] body = new byte[data.Length - 1];
                    Array.Copy(data, 1, body, 0, body.Length);
                    player = Serializer.DeserializePlayerDTO2(body);
                    break;

                default:
                    throw new InvalidDataException("unknown message type " + data[0]);
            }
            return type;
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir)
        {
            int ignoredInput;
            PlayerInput ignoredPlayerInput;
            PlayerInput[] ignoredPlayerInputs;
            float ignoredShotTick;
            return Read(data, out text, out player, out objectId, out pos, out rotY, out dir, out ignoredInput, out ignoredPlayerInput, out ignoredPlayerInputs, out ignoredShotTick);
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir,
            out int inputNumber)
        {
            PlayerInput ignoredPlayerInput;
            PlayerInput[] ignoredPlayerInputs;
            float ignoredShotTick;
            return Read(data, out text, out player, out objectId, out pos, out rotY, out dir, out inputNumber, out ignoredPlayerInput, out ignoredPlayerInputs, out ignoredShotTick);
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir,
            out PlayerInput input)
        {
            int ignoredInput;
            PlayerInput[] ignoredPlayerInputs;
            float ignoredShotTick;
            return Read(data, out text, out player, out objectId, out pos, out rotY, out dir, out ignoredInput, out input, out ignoredPlayerInputs, out ignoredShotTick);
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir,
            out PlayerInput[] inputs)
        {
            int ignoredInput;
            PlayerInput ignoredPlayerInput;
            float ignoredShotTick;
            return Read(data, out text, out player, out objectId, out pos, out rotY, out dir, out ignoredInput, out ignoredPlayerInput, out inputs, out ignoredShotTick);
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir,
            out PlayerInput[] inputs,
            out float shotTick)
        {
            int ignoredInput;
            PlayerInput ignoredPlayerInput;
            return Read(data, out text, out player, out objectId, out pos, out rotY, out dir, out ignoredInput, out ignoredPlayerInput, out inputs, out shotTick);
        }

        public static MsgType Read(
            byte[] data,
            out string text,
            out PlayerDTO2 player,
            out int objectId,
            out Vector3 pos,
            out float rotY,
            out Vector3 dir,
            out int inputNumber,
            out PlayerInput input,
            out PlayerInput[] inputs,
            out float shotTick)
        {
            text = null;
            player = new PlayerDTO2();
            objectId = 0;
            pos = Vector3.zero;
            rotY = 0f;
            dir = Vector3.zero;
            inputNumber = -1;
            input = default;
            inputs = null;
            shotTick = -1f;

            if (data == null || data.Length < 1) throw new InvalidDataException("empty message");

            MsgType type = (MsgType)data[0];
            switch (type)
            {
                case MsgType.Text:
                    BinaryReader readerText = new BinaryReader(new MemoryStream(data, 1, data.Length - 1));
                    text = readerText.ReadString();
                    break;

                case MsgType.Player:
                    byte[] bodyPlayer = new byte[data.Length - 1];
                    Array.Copy(data, 1, bodyPlayer, 0, bodyPlayer.Length);
                    player = Serializer.DeserializePlayerDTO2(bodyPlayer);
                    break;

                case MsgType.Transform:
                    if (data.Length >= 21)
                    {
                        byte[] bodyWithInput = new byte[data.Length - 1];
                        Array.Copy(data, 1, bodyWithInput, 0, bodyWithInput.Length);
                        Serializer.DeserializeTransformWithInput(bodyWithInput, out objectId, out pos, out rotY, out inputNumber);
                    }
                    else
                    {
                        byte[] bodyTransform = new byte[data.Length - 5];
                        Array.Copy(data, 1, bodyTransform, 0, bodyTransform.Length);
                        Serializer.DeserializeTransform(bodyTransform, out objectId, out pos);
                        rotY = BitConverter.ToSingle(data, data.Length - 4);
                    }
                    break;

                case MsgType.Shoot:
                    byte[] bodyShoot = new byte[data.Length - 1];
                    Array.Copy(data, 1, bodyShoot, 0, bodyShoot.Length);
                    Serializer.DeserializeShoot(bodyShoot, out objectId, out pos, out dir, out shotTick);
                    break;

                case MsgType.Input:
                    byte[] bodyInput = new byte[data.Length - 1];
                    Array.Copy(data, 1, bodyInput, 0, bodyInput.Length);
                    Serializer.DeserializeInputs(bodyInput, out objectId, out inputs);
                    if (inputs != null && inputs.Length > 0)
                        input = inputs[inputs.Length - 1];
                    break;

                default:
                    throw new InvalidDataException("unknown message type " + data[0]);
            }
            return type;
        }
    }
}