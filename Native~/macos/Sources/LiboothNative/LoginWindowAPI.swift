import CLiboothNative
import Darwin
import Foundation

@MainActor
private var loginWindowController: LoginWindowController?

@c(open_login_window)
public func openLoginWindow(_ callback: LoginCallback?) -> Int32 {
    guard Thread.isMainThread, let callback else {
        return Int32(LIBOOTH_ERROR)
    }
    
    return MainActor.assumeIsolated {
        guard loginWindowController == nil else {
            return Int32(LIBOOTH_ERROR)
        }
        
        let controller = LoginWindowController { result, cookies in
            loginWindowController = nil
            
            guard result == LIBOOTH_SUCCESS else {
                callback(result, 0, nil, nil)
                return
            }
            
            guard !cookies.isEmpty,
                  let count = Int32(exactly: cookies.count) else {
                callback(Int32(LIBOOTH_ERROR), 0, nil, nil)
                return
            }
            
            let origins = cookies.map { cookie in
                let domain = cookie.domain.drop(while: { $0 == "." })
                return strdup("https://\(domain)/")
            }
            
            let headers = cookies.map {
                strdup($0.setCookieHeader)
            }
            
            defer {
                origins.forEach { free($0) }
                headers.forEach { free($0) }
            }
            
            guard origins.allSatisfy({ $0 != nil }),
                  headers.allSatisfy({ $0 != nil }) else {
                callback(Int32(LIBOOTH_ERROR), 0, nil, nil)
                return
            }
            
            let originPointers = origins.map { $0.map { UnsafePointer($0) } }
            let headerPointers = headers.map { $0.map { UnsafePointer($0) } }
            
            originPointers.withUnsafeBufferPointer { origins in
                headerPointers.withUnsafeBufferPointer { headers in
                    callback(
                        result,
                        count,
                        origins.baseAddress,
                        headers.baseAddress
                    )
                }
            }
        }
        
        loginWindowController = controller
        controller.show()
        
        return Int32(LIBOOTH_SUCCESS)
    }
}

private extension HTTPCookie {
    var setCookieHeader: String {
        var attributes = ["\(name)=\(value)", "Path=\(path)"]
        
        if domain.hasPrefix(".") {
            attributes.append("Domain=\(domain)")
        }
        
        if isSecure {
            attributes.append("Secure")
        }
        
        if isHTTPOnly {
            attributes.append("HttpOnly")
        }
        
        if let expiresDate {
            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.timeZone = TimeZone(secondsFromGMT: 0)
            formatter.dateFormat = "EEE, dd MMM yyyy HH:mm:ss 'GMT'"
            
            attributes.append("Expires=\(formatter.string(from: expiresDate))")
        }
        
        return attributes.joined(separator: "; ")
    }
}
