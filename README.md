# PKG Sender (modificado por Deyrant)

Modificación en castellano del **[PKG Sender](https://github.com/Loopayeh/pkg-sender)** original de **[Loopayeh](https://github.com/Loopayeh)** (MIT).

> El proyecto base y casi todo el código son de Loopayeh. Aquí solo se documentan los cambios de este fork.

## Créditos

| Quién | Qué |
|-------|-----|
| **[Loopayeh](https://github.com/Loopayeh/pkg-sender)** | Autor original de PKG Sender |
| **[Deyrant](https://github.com/Deyrant)** | Mods de este fork |

### Cambios de este fork

- Interfaz y mensajes en **castellano**
- Filtro por **formato** (PKG, DLC, ffpfsc, GP5, Exfat, ZSTD…)
- **Control remoto desde el móvil** (`http://IP-DEL-PC:9898/`) con los mismos filtros
- **Compartir** activo al arrancar
- Recuerda y **reescanea** las últimas carpetas/discos al abrir la app
- Créditos visibles en la app y en la web remota

## Qué es PKG Sender

Instala juegos PS4/PS5 por LAN desde el PC: colas, carátulas, imágenes (`.exfat` / `.ffpfsc` / `.ffpkg`) a `/data/homebrew`. En PS5 se usa `pkg-receiver.elf`; en PS4, Remote Package Installer o GoldHEN.

## Uso rápido (este fork)

1. Arranca `PkgSender.exe` en el PC (misma red que la consola).
2. Añade carpetas o discos y espera el escaneo (las próximas veces se restauran solas).
3. En el móvil abre la URL que sale en la barra de estado, p. ej. `http://192.168.1.20:9898/`.
4. Con la consola y el receptor en marcha, instala o copia desde el móvil o desde el PC.

> ⚠ `pkg-receiver.elf` es **solo PS5**. No lo envíes a una PS4.

## Licencia

MIT — ver [LICENSE](LICENSE).  
Copyright original © 2026 Loopayeh.  
Modificaciones © 2026 Deyrant.

## Aviso

Proyecto independiente de homebrew. No afiliado a Sony. Usa solo contenido del que seas titular y en una consola con homebrew de forma responsable.
