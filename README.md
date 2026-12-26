# SimBlip

Golpe de gas y embrague automáticos para simuladores de coches en Windows. Lee las levas y los pedales directamente del volante y manda el acelerador y el embrague al juego a través de [vJoy](https://github.com/BrunnerInnovation/vJoy/releases).

## Modos

- **Golpe de gas al reducir** (auto-blip): intensidad, duración, retardo y bajada suave.
- **Embrague al subir**: profundidad y duración.
- **Ambos** a la vez.

Opcional: embrague también al reducir, corte de gas al subir, cambios reenviados por vJoy, botón del volante para activar o pausar, y perfiles por simulador o coche.

## Requisitos

- Windows 10 u 11 de 64 bits (usa .NET Framework 4.8, que ya viene con Windows 11 y con las versiones recientes de Windows 10).
- vJoy 2.2 o superior, con el dispositivo 1 y los ejes X e Y activados (es la configuración por defecto).

## Puesta en marcha

1. Instala vJoy. Cierra antes los simuladores y los programas del volante: si lo están usando, el instalador puede quedarse esperando.
2. Abre `SimBlip.exe` y, en **Controles**, pulsa «Detectar» para cada leva y cada pedal.
3. En **vJoy y juego**, pulsa «Activar modo asignación con las levas». Durante 3 minutos la leva de subir mueve el acelerador de vJoy y la de bajar el embrague.
4. Calibra el juego **sin pisar el acelerador ni el embrague**: usa las levas en esos dos pasos. Si pisas los pedales, el juego puede quedarse con el pedal físico en vez de con vJoy.
5. Deja la dirección, el freno y las levas asignados a tu volante, y desactiva el auto-blip y el auto-embrague del juego.

SimBlip tiene que estar abierto mientras juegas, porque el juego lee el acelerador de vJoy.

## Problemas frecuentes

| Síntoma | Causa y solución |
|---|---|
| «El vJoy #1 lo usa otro programa» | Solo un programa puede controlar cada dispositivo vJoy. MOZA Racing Lab, por ejemplo, lo ocupa al arrancar: ciérralo, o abre SimBlip antes. SimBlip reintenta la conexión cada 3 segundos. |
| El golpe de gas no llega al juego | El juego sigue leyendo el pedal físico. Repite la calibración con el modo asignación. |
| Cambia dos marchas de golpe | Tienes asignados a la vez la leva física y el botón de vJoy. |

## Rendimiento medido

En un PC con una base MOZA R12 (1000 informes por segundo):

- Reacción desde que Windows entrega la pulsación hasta que se envía a vJoy: unos 0,05–0,07 ms con levas reales.
- Final de cada acción: a unas centésimas de milisegundo del tiempo configurado (pulsaciones simuladas).
- Consumo: alrededor del 2 % de un núcleo y 42 MB de RAM.

No incluye la latencia del propio volante ni la del juego.

## Compilar

No hace falta instalar nada: usa el compilador de C# incluido en Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## Diagnóstico

```powershell
.\SimBlip.exe --diag diagnostico.txt       # volantes, pedales, ejes y estado de vJoy
.\SimBlip.exe --selftest autotest.txt      # tiempos con cambios simulados
.\SimBlip.exe --vjoycheck prueba_vjoy.txt  # comprueba que Windows recibe la salida de vJoy
```

Los perfiles y el registro de errores se guardan en `%APPDATA%\SimBlip`.

## Estado

Probado en iRacing con una base MOZA R12. En Assetto Corsa y otros simuladores debería funcionar igual, pero aún no se ha probado.
