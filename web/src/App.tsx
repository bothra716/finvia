/**
 * M0 surface. The shell deliberately contains no business logic:
 * `02-SYSTEM-ARCHITECTURE` §1.2 principle P4 places every rule on the server.
 * The keyboard command registry, routing and data surfaces arrive with the UI milestone.
 */
export function App() {
  return (
    <main className="shell">
      <p className="eyebrow">Finvia</p>
      <h1>Development foundation</h1>
      <p className="lede">
        Repository, build, test and architecture guards are in place. The application surface
        arrives with the accounting milestone.
      </p>
      <dl className="facts">
        <div>
          <dt>Stack</dt>
          <dd>.NET 10 · React · TypeScript · SQLite · PostgreSQL</dd>
        </div>
        <div>
          <dt>Host</dt>
          <dd>Shared by the browser client and the WPF + WebView2 desktop shell</dd>
        </div>
      </dl>
    </main>
  );
}
