import Foundation
import Security

/// The sync token lives in the keychain, not in a preferences file.
enum Keychain {
    private static let service = "app.junotes"

    private static func base(_ account: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
    }

    static func read(_ account: String) -> String? {
        var query = base(account)
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var item: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &item) == errSecSuccess, let data = item as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    /// Stores the value (an empty value removes the entry) and says how it went. The old entry is updated in place and only added when there is none (I13): deleting first
    /// would leave her without a key whenever the add then fails.
    @discardableResult
    static func write(_ value: String, for account: String) -> OSStatus {
        guard !value.isEmpty else {
            let status = SecItemDelete(base(account) as CFDictionary)
            return status == errSecItemNotFound ? errSecSuccess : status
        }
        let data = Data(value.utf8)
        let update: [String: Any] = [kSecValueData as String: data, kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlock]
        let status = SecItemUpdate(base(account) as CFDictionary, update as CFDictionary)
        guard status == errSecItemNotFound else { return status }
        var add = base(account)
        add[kSecValueData as String] = data
        add[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlock
        return SecItemAdd(add as CFDictionary, nil)
    }
}
