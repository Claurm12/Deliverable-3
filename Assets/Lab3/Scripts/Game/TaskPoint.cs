using UnityEngine;

namespace Delivery3
{
    public enum TaskType
    {
        HoldKey = 0,        // Surtidor: mantener E durante X segundos
        CarAlarmMash = 1,   // Coche: pulsar E repetidamente para apagar alarma
        KeyCombo = 2,       // Farola/Panel: secuencia de 4 teclas (Q, E, R, T)
        TalkToNpc = 3,      // Informante: spawnea un muñeco en un punto random
        StandZone = 4       // Clásica: quedarse dentro del círculo sin pulsar nada
    }

    public class TaskPoint : MonoBehaviour
    {
        public TaskType taskType = TaskType.HoldKey;
        [Min(0.5f)] public float radius = 2.5f;
        [Min(1f)] public float durationOrHits = 6f;

        [Header("Opcional: luz intermitente para coches o farolas")]
        public Light alarmLight;

        [Header("Solo para TalkToNpc: posibles posiciones donde aparece el muñeco")]
        public Transform[] npcSpawnPoints;

        void OnDrawGizmos()
        {
            Gizmos.color = taskType == TaskType.CarAlarmMash ? Color.red :
                           taskType == TaskType.KeyCombo ? Color.magenta :
                           taskType == TaskType.TalkToNpc ? Color.cyan : Color.yellow;
            Gizmos.DrawWireSphere(transform.position, radius);

            if (taskType == TaskType.TalkToNpc && npcSpawnPoints != null)
            {
                Gizmos.color = Color.cyan;
                for (int i = 0; i < npcSpawnPoints.Length; i++)
                {
                    if (npcSpawnPoints[i] != null)
                        Gizmos.DrawWireSphere(npcSpawnPoints[i].position, radius);
                }
            }
        }
    }
}