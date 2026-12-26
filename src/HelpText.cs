namespace SimBlip
{
    internal static class HelpText
    {
        public const string Text =
@"CÓMO FUNCIONA
SimBlip lee tus levas y pedales directamente del volante (Raw Input, sin esperar al juego) y le pasa al juego el acelerador y el embrague a través de un mando virtual vJoy. Cuando pulsas una leva reacciona en microsegundos: golpe de gas al reducir, embrague al subir, o las dos cosas.

1) INSTALAR vJoy (una sola vez)
 • Pulsa «Descargar vJoy (web)» en la página «vJoy y juego», descarga el instalador para Windows 10/11 e instálalo. Reinicia si te lo pide.
 • Abre «Configure vJoy»: el dispositivo 1 debe tener al menos los ejes X e Y y 8 botones (viene así por defecto). Pulsa Apply.
 • Vuelve a SimBlip: en «Panel» debe aparecer «Conectado a vJoy #1».

2) CONFIGURAR SimBlip
 • Página «Controles»: pulsa «Detectar» en «Subir marcha» y toca la leva derecha. Igual con «Bajar marcha».
 • Acelerador: pulsa «Detectar», pisa el acelerador A FONDO y suéltalo. Queda asignado y calibrado.
 • Embrague (opcional): igual que el acelerador.
 • En «Panel» comprueba que las barras «→ juego» se mueven al pisar.

3) ASSETTO CORSA (o Content Manager → Ajustes → Assetto Corsa → Controles)
 • Dirección, freno y force feedback: tu volante, como siempre.
 • Acelerador: dispositivo «vJoy Device», eje X. Truco: en «vJoy y juego» pulsa «Mover acelerador», vuelve al juego y en 3 segundos el eje se moverá solo para que el juego lo detecte.
 • Embrague: «vJoy Device», eje Y («Mover embrague»).
 • Cambios: deja tus levas físicas como siempre.
 • En Ayudas, DESACTIVA el «auto-blip» y el «auto-embrague» del juego.
 • Calibra en el juego el acelerador y el embrague de vJoy para que vayan de 0 a 100 %.

3b) iRACING
 • Antes de calibrar, en SimBlip → «vJoy y juego» pulsa «ACTIVAR MODO ASIGNACIÓN CON LAS LEVAS». Durante 3 minutos tus levas no cambian de marcha: la leva SUBIR mueve el acelerador de vJoy y la leva BAJAR el embrague (suena un pitido corto).
 • En iRacing: Ajustes → Controles → asistente de calibración.
 • Dirección y freno: tu volante, como siempre.
 • Paso del ACELERADOR: NO pises el pedal (si lo pisas se mueven dos ejes y iRacing se queda con el del pedal físico). Pulsa una vez la leva SUBIR y espera unos 5 s mientras la barra sube y baja 3 veces. Luego pasa al siguiente paso.
 • Paso del EMBRAGUE: igual, con la leva BAJAR.
 • Al terminar pulsa «SALIR DEL MODO ASIGNACIÓN» (o espera a que se acaben los 3 minutos).
 • Para comprobarlo: en el coche, al pisar el acelerador SimBlip lo reenvía a vJoy y el coche debe acelerar normal; al reducir verás subir las vueltas.
 • Algunos coches de iRacing con levas ya hacen el golpe de gas solos, como el coche real. En esos puedes usar el modo «Embrague al subir» o pausar SimBlip.

4) OTROS SIMULADORES (ACC, AC EVO, rFactor 2, Le Mans Ultimate, Automobilista 2, RaceRoom, BeamNG…)
 Lo mismo: acelerador y embrague → vJoy (ejes X e Y); dirección, freno y levas → tu volante. Crea un perfil por simulador o por coche con «Nuevo…» en el Panel.

MODOS
 • Golpe de gas al reducir: al pulsar la leva de bajar, el acelerador sube a la «Intensidad» durante la «Duración».
 • Embrague al subir: al pulsar la leva de subir, el embrague se pisa a la «Profundidad» durante la «Duración».
 • Ambos: las dos cosas.
 Si ya estás pisando más que el golpe de gas, manda tu pie (se usa siempre el valor mayor).

CAMBIOS SINCRONIZADOS (opcional, página «vJoy y juego»)
 Normalmente el juego recibe tu leva y SimBlip el gas/embrague prácticamente a la vez. Si quieres que el embrague o el gas lleguen SIEMPRE antes que el cambio, activa «Reenviar los cambios por vJoy». Después, en el juego, asigna Subir/Bajar marcha a los botones 1 y 2 de vJoy («Pulsar SUBIR/BAJAR») y QUITA tus levas físicas de esas funciones, o cambiarás dos marchas de golpe.

AJUSTES ORIENTATIVOS (punto de partida, prueba y ajusta)
 • GT y turismos con secuencial: 50–65 %, 80–120 ms.
 • Fórmulas y motores muy revolucionados: 65–85 %, 60–90 ms.
 • Clásicos y caja en H con levas: 40–60 %, 150–220 ms + «Pisar también el embrague al reducir».
 Si el coche da tirones o bloquea rueda al reducir, sube la intensidad o la duración. Si se pasa de vueltas, bájalas.

BOTÓN ON/OFF
 Asigna un botón del volante en «Controles» para activar o pausar la asistencia en plena carrera: suena un pitido agudo al activar y uno grave al pausar. En pausa, el acelerador y el embrague siguen funcionando con normalidad.

PROBLEMAS FRECUENTES
 • El juego no ve vJoy: abre «Dispositivos de juego» (botón en «vJoy y juego») y comprueba que «vJoy Device» se mueve al pisar con SimBlip abierto.
 • Cambia dos marchas: tienes asignados a la vez la leva física y el botón de vJoy.
 • SimBlip debe estar abierto mientras juegas, porque el juego lee el acelerador de vJoy. Al cerrarlo, SimBlip deja el gas y el embrague a 0.
 • Si usas Joystick Gremlin u otro programa con vJoy, elige otro número de dispositivo vJoy para SimBlip.
 • Registro de errores: %APPDATA%\SimBlip\simblip.log   ·   Perfiles: %APPDATA%\SimBlip\perfiles
";
    }
}
