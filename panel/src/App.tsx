import { ErrorState, Loading } from './components/State'
import { Header } from './components/Header'
import { Overview } from './components/Overview'
import { SiteDetailPage } from './components/SiteDetailPage'
import { useDashboard, useHashRoute } from './hooks'

export default function App() {
  const route = useHashRoute()
  const { sites, incidents, error, live, reload } = useDashboard()

  let body
  if (!sites || !incidents) {
    body = error ? <ErrorState message={error} onRetry={reload} /> : <Loading />
  } else if (route.name === 'site') {
    body = (
      <SiteDetailPage
        key={route.id}
        id={route.id}
        summary={sites.find((s) => s.id === route.id)}
        incidents={incidents}
      />
    )
  } else {
    body = <Overview sites={sites} incidents={incidents} />
  }

  return (
    <>
      <Header live={live} />
      <main className="page">
        {error && sites && <div className="banner error">Veriler yenilenemedi: {error}</div>}
        {body}
      </main>
    </>
  )
}
