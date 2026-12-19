import { lazy, StrictMode, Suspense, useEffect, useState } from 'react'
import { createRoot } from 'react-dom/client'
import './style.css'
import { LiveExplorer } from './LiveExplorer'

const Cards = lazy(() => import('./App'))
const isCards = () => new URLSearchParams(location.search).has('cards')
function Explorer() {
  const [cards,setCards] = useState(isCards)
  const [visited,setVisited] = useState(!cards)
  useEffect(() => {
    function sync() {
      setCards(isCards())
      if (!isCards()) setVisited(true)
    }
    window.addEventListener('popstate',sync)
    return () => window.removeEventListener('popstate',sync)
  },[])
  useEffect(() => {
    document.title = 'Megablock · ' + (cards ? 'Model Cards & 4-City Benchmarks' : 'Live Engine 4C')
  },[cards])
  function switchView(next: boolean) {
    history.pushState(null,'',next ? '?cards' : location.pathname)
    if (!next) setVisited(true)
    setCards(next)
  }
  return <>
    {visited && <div hidden={cards}><LiveExplorer active={!cards} showCards={() => switchView(true)}/></div>}
    {cards && <Suspense fallback={<div className="loading">Loading model cards…</div>}>
      <Cards showLive={() => switchView(false)}/>
    </Suspense>}
  </>
}
createRoot(document.getElementById('root')!).render(<StrictMode><Explorer/></StrictMode>)
