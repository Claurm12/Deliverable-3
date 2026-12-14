using UnityEngine;

namespace Delivery3
{
    public enum TaskType
    {
        HoldKey = 0,        // Surtidor: mantener E durante X segundos
        CarAlarmMash = 1,   // Coche: pulsar E repetidamente para apagar alarma
        KeyCombo = 2,       // Farola: secuencia de 4 teclas (Q, E, R, T)
        TalkToNpc = 3,      // Informante: seguir a un NPC y mantener E
        StandZone = 4       // Circulo: quedarse dentro del círculo sin pulsar nada
    }

    public class TaskPoint : MonoBehaviour
    {
        public TaskType taskType = TaskType.HoldKey;
        [Min(0.5f)] public float radius = 2.5f;
        public float durationOrHits = 6f;
        [Header("Opcional: luz o sonido de alarma para coches")]
        public Light alarmLight;

        void OnDrawGizmos()
        {
            Gizmos.color = taskType == TaskType.CarAlarmMash ? Color.red :
                           taskType == TaskType.KeyCombo ? Color.magenta :
                           taskType == TaskType.TalkToNpc ? Color.cyan : Color.yellow;
            Gizmos.DrawWireSphere(transform.position, radius);
        }
    }
}