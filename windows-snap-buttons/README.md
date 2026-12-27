# SnapButtons

Piccola app per Windows 10/11 che aggiunge **tre pulsanti sulla barra del titolo delle finestre aperte**,
subito a sinistra dei pulsanti riduci a icona / ingrandisci / chiudi:

| Pulsante | Cosa fa |
|---|---|
| 🖥→🖥 | Sposta la finestra sull'**altro monitor** (con più di due monitor passa al successivo, da sinistra a destra). Mantiene posizione e dimensioni in proporzione; se la finestra era ingrandita, resta ingrandita. |
| ◧ | Mette la finestra sulla **metà sinistra** dello schermo in cui si trova. |
| ◨ | Mette la finestra sulla **metà destra** dello schermo in cui si trova. |

Inoltre, un **clic con il tasto centrale del mouse sulla barra del titolo** sposta la finestra
sull'altro monitor. Vale solo sulla barra del titolo vera e propria: altrove (schede del browser,
link, contenuto della finestra) il clic centrale funziona come sempre.

Alcuni programmi (per esempio **AutoCAD**) disegnano da soli la barra del titolo e non dicono a Windows
dove si trova. Per questi c'è un elenco, *Avanzate → Programmi con barra del titolo personalizzata…*:
per i programmi elencati conta come barra del titolo tutta la striscia in alto della finestra.
AutoCAD (`acad.exe`) è già in elenco. Se il clic centrale non funziona in un programma, attiva
*Avanzate → Registro diagnostico del clic centrale*, fai un clic centrale sulla sua barra e apri il registro:
c'è il nome dell'eseguibile da aggiungere all'elenco e la risposta che il programma ha dato.

Sulle finestre non attive i pulsanti sono grigi; cliccarli esegue il comando e porta la finestra in primo piano.

L'app non ha una finestra principale: vive nell'area di notifica (vicino all'orologio).
Clic destro sull'icona per:

- **Pulsanti attivi**: attiva o disattiva i pulsanti (anche con un clic sinistro sull'icona);
- **Su tutte le finestre**: se tolto, i pulsanti compaiono solo sulla finestra attiva;
- **Clic centrale sulla barra del titolo: cambia monitor**: attiva o disattiva il clic centrale;
- **Avvia con Windows**: la avvia a ogni accesso;
- **Esci**.

## Come si usa

1. Scarica `SnapButtons.exe` (è autonomo: non serve installare .NET).
2. Avvialo. Al primo avvio Windows SmartScreen potrebbe avvisare che l'app non è firmata:
   *Ulteriori informazioni → Esegui comunque*.
3. Clicca su una finestra: i pulsanti compaiono sulla sua barra del titolo.

## Come funziona

Windows non permette di aggiungere pulsanti veri dentro la barra del titolo di un altro programma
(servirebbe iniettare codice in ogni processo). SnapButtons fa come le utility di questo tipo:
posiziona sopra la barra del titolo di ogni finestra una piccola striscia che **non prende mai il focus**
e che sta nell'ordine di sovrapposizione subito sopra la sua finestra: se un'altra finestra la copre,
copre anche i pulsanti.

Per non pesare sul sistema è tutto guidato da eventi di Windows (`SetWinEventHook`): quando una finestra
si sposta viene riposizionata solo la sua striscia; quando le finestre si aprono, chiudono o cambiano ordine
si fa un solo aggiornamento cumulativo. Un controllo di sicurezza gira una volta al secondo.

Il clic centrale usa un hook del mouse (`WH_MOUSE_LL`) che lavora solo per il tasto centrale: chiede
alla finestra sotto il cursore che cosa c'è in quel punto (`WM_NCHITTEST`) e interviene solo se la risposta
è "barra del titolo".

- La posizione dei pulsanti di sistema viene letta da DWM (`DWMWA_CAPTION_BUTTON_BOUNDS`); se non è
  disponibile si usa la misura standard di Windows 10/11.
- Le dimensioni seguono la scala DPI di ogni monitor; i colori seguono il tema chiaro/scuro di Windows.
- Le metà dello schermo usano l'area di lavoro (esclusa la barra delle applicazioni) e compensano
  i bordi invisibili delle finestre, così non restano spazi vuoti.

## Limiti noti

- Le finestre di programmi eseguiti **come amministratore** non possono essere spostate da un'app
  normale: in quel caso avvia anche SnapButtons come amministratore.
- Nei programmi con barra del titolo personalizzata (Chrome, Edge, VS Code, Teams…) i pulsanti
  possono coprire una piccola parte della barra, ad esempio l'area libera accanto alle schede.
- Finestre a schermo intero, finestre di strumenti e finestre di sistema (barra delle applicazioni,
  desktop, menu Start) vengono ignorate.

## Compilare

Serve il .NET 8 SDK.

```powershell
dotnet publish src -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

L'eseguibile finisce in `dist\SnapButtons.exe`. Il workflow GitHub
`.github/workflows/snapbuttons.yml` lo compila anche a ogni modifica di questa cartella
(scaricabile dagli "Artifacts" dell'esecuzione).

## Struttura

- `src/Program.cs` – avvio, istanza unica, icona nell'area di notifica e menu.
- `src/Tracker.cs` – tiene una striscia di pulsanti su ogni finestra, con gli hook `SetWinEventHook`.
- `src/MiddleClickHook.cs` – clic centrale sulla barra del titolo → altro monitor.
- `src/AppFiles.cs` – elenco dei programmi con barra personalizzata e registro diagnostico (`%LOCALAPPDATA%\SnapButtons`).
- `src/OverlayForm.cs` – la barretta con i tre pulsanti (disegno, hover, tooltip, clic senza focus).
- `src/WindowActions.cs` – sposta su altro monitor, metà sinistra, metà destra.
- `src/WindowHelper.cs` – quali finestre gestire e dove mettere i pulsanti.
- `src/Native.cs` – dichiarazioni Win32/DWM.
