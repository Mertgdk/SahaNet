export function Loading({ text = 'Yükleniyor...' }: { text?: string }) {
  return (
    <div className="state" role="status">
      <span className="spinner" aria-hidden="true" />
      {text}
    </div>
  )
}

export function ErrorState({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div className="state error" role="alert">
      <strong>{message}</strong>
      {onRetry && (
        <>
          <span className="muted">Birkaç saniye içinde kendiliğinden yeniden denenecek.</span>
          <button type="button" className="btn" onClick={onRetry}>
            Şimdi dene
          </button>
        </>
      )}
    </div>
  )
}
