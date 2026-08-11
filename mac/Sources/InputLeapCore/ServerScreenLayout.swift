public enum ScreenDirection: Sendable {
    case left
    case right
    case up
    case down
}

public struct ServerScreenLayout: Sendable {
    public let localScreenName: String
    private let gridScreens: [[String?]]

    public init(localScreenName: String, gridScreens: [[String?]]) {
        self.localScreenName = localScreenName
        self.gridScreens = gridScreens
    }

    public func neighbor(of screenName: String, toward direction: ScreenDirection) -> String? {
        guard let position = position(of: screenName) else { return nil }

        let destination: (row: Int, column: Int)
        switch direction {
        case .left:
            destination = (position.row, position.column - 1)
        case .right:
            destination = (position.row, position.column + 1)
        case .up:
            destination = (position.row - 1, position.column)
        case .down:
            destination = (position.row + 1, position.column)
        }

        guard gridScreens.indices.contains(destination.row),
              gridScreens[destination.row].indices.contains(destination.column) else { return nil }
        return gridScreens[destination.row][destination.column]
    }

    private func position(of screenName: String) -> (row: Int, column: Int)? {
        for row in gridScreens.indices {
            for column in gridScreens[row].indices {
                if gridScreens[row][column]?.caseInsensitiveCompare(screenName) == .orderedSame {
                    return (row, column)
                }
            }
        }
        return nil
    }
}
