# SnapButtons

Piccola app per Windows 10/11 che aggiunge **tre pulsanti sulla barra del titolo della finestra attiva**,
subito a sinistra dei pulsanti riduci a icona / ingrandisci / chiudi:

| Pulsante | Cosa fa |
|---|---|
| 🖥→🖥 | Sposta la finestra sull'**altro monitor** (con più di due monitor passa al successivo, da sinistra a destra). Mantiene posizione e dimensioni in proporzione; se la finestra era ingrandita, resta ingrandita. |
| ◧ | Mette la finestra sulla **metà sinistra** dello schermo in cui si trova. |
| ◨ | Mette la finestra sulla **metà destra** dello schermo in cui si trova. |

L'app non ha una finestra principale: vive nell'area di notifica (vicino all'orologio).
Clic destro sull'icona per:

- **Pulsanti attivi**: attiva o disattiva i pulsanti (anche con un clic sinistro sull'icona);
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
segue la finestra in primo piano e posiziona sopra la sua barra del titolo una piccola finestra
"sempre in primo piano" che **non prende mai il focus**, quindi la finestra su cui lavori resta attiva.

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
- `src/Tracker.cs` – segue la finestra attiva con gli hook `SetWinEventHook`.
- `src/OverlayForm.cs` – la barretta con i tre pulsanti (disegno, hover, tooltip, clic senza focus).
- `src/WindowActions.cs` – sposta su altro monitor, metà sinistra, metà destra.
- `src/WindowHelper.cs` – quali finestre gestire e dove mettere i pulsanti.
- `src/Native.cs` – dichiarazioni Win32/DWM.
