using System.IO;
using UnityEngine;

namespace Delivery3
{
    public class InformantNpc : NetObject
    {
        public const byte TypeId = 202;

        public override bool InterpolateTransform => false;

        public override void Write(BinaryWriter writer)
        {
            writer.Write(transform.position.x);
            writer.Write(transform.position.y);
            writer.Write(transform.position.z);
            writer.Write(transform.eulerAngles.y);
        }

        public override void Read(BinaryReader reader)
        {
            Vector3 pos = new Vector3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());

            float yaw = reader.ReadSingle();

            transform.position = pos;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }
    }
}