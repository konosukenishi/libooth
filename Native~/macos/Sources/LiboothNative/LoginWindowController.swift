import AppKit
import CLiboothNative
import WebKit

@MainActor
final class LoginWindowController:
    NSWindowController,
    NSWindowDelegate,
    WKNavigationDelegate,
    URLSessionTaskDelegate
{
    private static let loginURL = URL(
        string: "https://booth.pm/users/sign_in"
    )!
    
    private static let libraryURL = URL(
        string: "https://accounts.booth.pm/library"
    )!
    
    private let webView: WKWebView
    private var completion: ((Int32, [HTTPCookie]) -> Void)?
    private var authenticationTask: Task<Void, Never>?
    
    init(completion: @escaping (Int32, [HTTPCookie]) -> Void) {
        self.completion = completion
        
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        
        webView = WKWebView(
            frame: NSRect(x: 0, y: 0, width: 480, height: 720),
            configuration: configuration
        )
        
        let window = NSWindow(
            contentRect: webView.bounds,
            styleMask: [.titled, .closable, .resizable],
            backing: .buffered,
            defer: false
        )
        
        window.title = "Log in to BOOTH"
        window.contentView = webView
        window.minSize = NSSize(width: 400, height: 480)
        window.center()
        
        super.init(window: window)
        
        window.delegate = self
        webView.navigationDelegate = self
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported.")
    }
    
    func show() {
        showWindow(nil)
        webView.load(URLRequest(url: Self.loginURL))
    }
    
    func windowWillClose(_ notification: Notification) {
        completeLogin(with: Int32(LIBOOTH_CANCELLED))
    }
    
    func webView(
        _ webView: WKWebView,
        didFinish navigation: WKNavigation!
    ) {
        completeLoginIfAuthenticated()
    }
    
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        completeLogin(with: Int32(LIBOOTH_ERROR))
    }
    
    nonisolated func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping @Sendable (URLRequest?) -> Void
    ) {
        completionHandler(nil)
    }
    
    private func completeLogin(
        with result: Int32,
        cookies: [HTTPCookie] = []
    ) {
        guard let completion else {
            return
        }
        
        self.completion = nil
        
        authenticationTask?.cancel()
        authenticationTask = nil
        
        webView.navigationDelegate = nil
        webView.stopLoading()
        window?.delegate = nil
        
        if result != LIBOOTH_CANCELLED {
            close()
        }
        
        completion(result, cookies)
    }
    
    private func completeLoginIfAuthenticated() {
        guard completion != nil else {
            return;
        }
        
        authenticationTask?.cancel()
        
        authenticationTask = Task {
            let cookies = await webView.configuration
                .websiteDataStore.httpCookieStore.allCookies()
                .filter {
                    let domain = $0.domain.lowercased()
                    return domain == "booth.pm" || domain.hasSuffix(".booth.pm")
                }
            
            guard !Task.isCancelled, !cookies.isEmpty else {
                return;
            }
            
            let configuration = URLSessionConfiguration.ephemeral
            configuration.timeoutIntervalForRequest = 15
            
            for cookie in cookies {
                configuration.httpCookieStorage?.setCookie(cookie)
            }
            
            let session = URLSession(
                configuration: configuration,
                delegate: self,
                delegateQueue: nil
            )
            
            defer {
                session.invalidateAndCancel()
            }
            
            guard let (_, response) = try? await session.data(from: Self.libraryURL),
                  !Task.isCancelled,
                  (response as? HTTPURLResponse)?.statusCode == 200 else {
                return
            }
            
            completeLogin(with: Int32(LIBOOTH_SUCCESS), cookies: cookies)
        }
    }
}
