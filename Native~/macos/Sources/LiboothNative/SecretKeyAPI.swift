import CLiboothNative
import Foundation
import Security

@c(get_secret_key)
public func getSecretKey(
    _ buffer: UnsafeMutablePointer<UInt8>?,
    _ bufferSize: Int32
) -> Int32 {
    let keySize = Int(LIBOOTH_SECRET_KEY_SIZE)
    
    guard let buffer, bufferSize >= LIBOOTH_SECRET_KEY_SIZE else {
        return Int32(LIBOOTH_ERROR)
    }
    
    let query: [String: Any] = [
        kSecClass as String: kSecClassGenericPassword,
        kSecAttrService as String: "dev.konosuke.libooth",
        kSecAttrAccount as String: "encryption-key"
    ]
    
    var readQuery = query
    readQuery[kSecReturnData as String] = true
    readQuery[kSecMatchLimit as String] = kSecMatchLimitOne
    
    var result: CFTypeRef?
    var status = SecItemCopyMatching(
        readQuery as CFDictionary,
        &result
    )
    
    if status == errSecItemNotFound {
        var key = [UInt8](repeating: 0, count: keySize)
        
        let randomStatus = key.withUnsafeMutableBytes { bytes in
            SecRandomCopyBytes(
                kSecRandomDefault,
                bytes.count,
                bytes.baseAddress!
            )
        }
        
        guard randomStatus == errSecSuccess else {
            return Int32(LIBOOTH_ERROR)
        }
        
        let data = Data(key)
        var attributes = query
        attributes[kSecValueData as String] = data
        
        status = SecItemAdd(attributes as CFDictionary, nil)
        
        if status == errSecDuplicateItem {
            status = SecItemCopyMatching(
                readQuery as CFDictionary,
                &result
            )
        } else if status == errSecSuccess {
            result = data as CFData
        }
    }
    
    guard status == errSecSuccess,
          let key = result as? Data,
          key.count == keySize else {
        return Int32(LIBOOTH_ERROR)
    }
    
    key.copyBytes(to: buffer, count: keySize)
    return Int32(LIBOOTH_SUCCESS)
}
