import { CodeXml, FileText, Globe, ListChecks } from 'lucide-react'

// Each one starts a sentence for the owner to finish. Nothing is sent.
const STARTERS = [
  { icon: Globe, title: 'Build a web page', detail: 'Describe it, then preview it here', text: 'Build a one-page website for ' },
  { icon: CodeXml, title: 'Work on code', detail: 'Explain, fix or write something', text: 'Help me with this code: ' },
  { icon: FileText, title: 'Summarize text', detail: 'Paste notes or attach a file', text: 'Summarize the key points of this: ' },
  { icon: ListChecks, title: 'Plan a project', detail: 'Turn a goal into clear steps', text: 'Make a step-by-step plan to ' },
]

export default function PortalStarters({ disabled, onChoose }) {
  return <ul className="portal-starters" aria-label="Ideas to start with">
    {STARTERS.map(({ icon: Icon, title, detail, text }) => <li key={title}>
      <button type="button" disabled={disabled} onClick={() => onChoose(text)}><Icon size={18} strokeWidth={1.7} aria-hidden="true" /><span><strong>{title}</strong><small>{detail}</small></span></button>
    </li>)}
  </ul>
}
