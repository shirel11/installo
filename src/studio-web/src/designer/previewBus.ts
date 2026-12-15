// "Test UI" of the header: goes to the Installer screens page and opens the real preview of the screen that is open there.
// The designer may not be mounted yet when the button is pressed, so the request waits for it.
type Listener = () => void;

let listener: Listener | undefined;
let pending = false;

/** Asks the designer to open the real preview (now, or as soon as it is on the screen). */
export function requestPreview(): void {
  if (listener) listener();
  else pending = true;
}

/** True while a request waits for the designer. */
export const previewPending = (): boolean => pending;

/** The designer listens; a request that came before it was there is answered at once. Returns the way to stop listening. */
export function listenForPreview(fn: Listener): () => void {
  listener = fn;
  if (pending) {
    pending = false;
    fn();
  }
  return () => {
    if (listener === fn) listener = undefined;
  };
}
