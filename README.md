# ***Final Deliverable***
Documentación de la demo final del proyecto
# ***Documentación***

## **Cómo ejecutar el proyecto**
Tanto el servidor como el cliente forman parte del mismo .exe. Al ejecutar el .exe, aparecerá el menú principal, donde, además de cambiar el nombre, podremos crear una partida convirtiéndonos en el host (parte del servidor) o unirnos a una partida que otra persona haya creado (parte del servidor).

### Versión de Unity
6000.3.16f1

## **Escena principal**
La primera escena que aparece al ejecutar el programa es la L3_Menu; de ahí va pasando por diferentes pantallas siguiendo este esquema:
   <p align="center">  L3_Menu </p>
   <p align="center">   ⬇️ </p>
     <p align="center"> L3_CreateGame / L3_JoinGame  </p>
   <p align="center">  ⬇️  </p>
  <p align="center"> L3_WaitingRoom  </p>
    <p align="center">  ⬇️  </p>
    <p align="center"> L3_Game  </p>

## **Input**
Se utilizan estos controles porque son los controles de movimiento típicos para juegos de PC.
### Movimiento
W y UpArrow -> Mover hacia arriba <br>
S y DownArrow -> Mover hacia abajo <br>
A Y LeftArrow -> Mover hacia la izquierda <br>
D y RightArrow -> Mover hacia la derecha <br>
Barra espaciadora -> Saltar <br>

### Atacar
F -> Botón para disparar (solo Hunters)

## **Inicio de partida y condición de victoria**
Al iniciar la partida, los roles de equipo se asignan aleatoriamente. Cada jugador formará parte de un equipo; el equipo de los Hunters tendrá que encontrar a los Chased antes de que se acabe el tiempo. Mientras los Chased deberán cumplir todas las misiones antes de que se acabe el tiempo, el equipo que logre su objetivo gana.

## **Contribución de cada miembro del equipo**
| **Miembro** | **Tareas realizadas** | 
| ------------- | ------------- |
| *Claudia Ruiz* | - Predicción en el cliente y reconciliación en el servidor <br> - Interpolación de entidades y reloj de renderizado <br> - Lag compensation y Tells <br> - Simulador de red y overlay de diagnóstico <br> - Bugs Delivery 4 (Atravesar + Animaciones)<br>- Ajustes de la bala<br> - Posición random chased <br> - Solución de bugs<br> - Documentación <br>|
| *Víctor González* |- Mejora de misiones e implementación de más misiones <br> - Readme <br> - Bugs atravesar coches al saltar <br> - Mejoras de la cámara <br>|
| *Saüc Pellejero* |- Flecha para guiar al jugador <br>|
| *Martí Mach* |- Efectos de sonido y música <br> - Ajustar la velocidad de la bala <br>|


## **Authors**

- ***Cluadia Ruiz*** [@Claurm12](https://www.github.com/Claurm12)
- ***Víctor González*** [@TheWolfG145](https://www.github.com/TheWolfG145)
- ***Saüc Pellejero*** [@ZReiNa](https://github.com/ZReiNa)
- ***Martí Mach*** [@0psycada](https://github.com/0psycada)
