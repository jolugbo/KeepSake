import { Component } from "react";

export default class AppErrorBoundary extends Component {
  state = { hasError: false };

  static getDerivedStateFromError() {
    return { hasError: true };
  }

  componentDidCatch(error, info) {
    console.error("KeepSake UI rendering failed.", error, info.componentStack);
  }

  render() {
    if (this.state.hasError) {
      return <main className="app-error-page" role="alert">
        <p>KEEP SAKE · RECOVERY</p>
        <h1>That view didn’t load.</h1>
        <span>Your work is safe. Reload the page to try again, or return to the landing page.</span>
        <div><button onClick={() => window.location.reload()}>Reload page</button><a href="/">Go to KeepSake</a></div>
      </main>;
    }
    return this.props.children;
  }
}
