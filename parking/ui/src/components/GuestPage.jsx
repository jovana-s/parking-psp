import Logo from './Logo.jsx'

/** Frame for the login and registration pages: the app's sign above a centred card. */
export default function GuestPage({ title, children }) {
  return (
    <main className="page narrow">
      <div className="guest-logo"><Logo /></div>
      <div className="card">
        <h1>{title}</h1>
        {children}
      </div>
    </main>
  )
}
